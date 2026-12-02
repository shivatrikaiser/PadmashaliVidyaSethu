using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PadmashaliVidyaSetu.Api.Authentication;
using PadmashaliVidyaSetu.Api.Common;
using PadmashaliVidyaSetu.Api.Configuration;
using PadmashaliVidyaSetu.Api.Data;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Entities.Accounts;
using PadmashaliVidyaSetu.Api.Entities.Compliance;
using PadmashaliVidyaSetu.Api.Entities.Events;
using PadmashaliVidyaSetu.Api.Logging;

namespace PadmashaliVidyaSetu.Api.Services.Quiz;

public interface IQuizService
{
    Task<QuizSessionDto> StartAsync(string registrationId, int eventId, StartQuizRequest request, CancellationToken ct);
}

/// <summary>
/// Quiz events, powered by IQ Explore. A member registered for a quiz event plays it in the app while it is live
/// (everyone at the same time). Each PVS member is a separate IQ Explore user with their own mobile number: the first
/// time a member starts a quiz, IQ Explore links the user with that number (or creates one) to the member's PVS
/// registration ID. Members of one account who share the account's number therefore need their own number to play
/// (verified with a code, then saved as the member's mobile number). Scores stay in IQ Explore ("PVS Quiz" activity).
/// </summary>
public sealed class QuizService(
    AppDbContext db,
    IIqExploreClient iqExplore,
    ICurrentUserService currentUser,
    IAuditLogger audit,
    IOptions<RegistrationOptions> registrationOptions,
    TimeProvider clock,
    ILogger<QuizService> logger) : IQuizService
{
    /// <summary>Upcoming / Live / Ended, from the event date and the quiz times (India time).</summary>
    public static string Status(Event e, DateTime nowInIndia)
    {
        if (!e.IsQuiz || e.QuizStartTime is not { } start || e.QuizEndTime is not { } end) return QuizStatuses.Ended;
        var opens = e.EventDate.ToDateTime(start);
        var closes = e.EventDate.ToDateTime(end);
        return nowInIndia < opens ? QuizStatuses.Upcoming : nowInIndia <= closes ? QuizStatuses.Live : QuizStatuses.Ended;
    }

    public async Task<QuizSessionDto> StartAsync(string registrationId, int eventId, StartQuizRequest request, CancellationToken ct)
    {
        var accountId = currentUser.RequireAccountId();
        var member = await db.Members
            .Where(m => m.RegistrationId == registrationId && m.AccountId == accountId && m.IsActive)
            .Include(m => m.Account).Include(m => m.Gender).Include(m => m.Temple)
            .SingleOrDefaultAsync(ct)
            ?? throw new NotFoundException("Member not found.");

        var registration = await db.EventRegistrations.AsNoTracking()
            .Include(r => r.Event)
            .Include(r => r.Groups).ThenInclude(g => g.EventGroup)
            .SingleOrDefaultAsync(r => r.EventId == eventId && r.RegistrationId == registrationId && r.IsActive
                                       && r.Event.IsActive && r.Event.IsPublished, ct)
            ?? throw new NotFoundException("This member is not registered for this quiz.");
        var ev = registration.Event;
        if (!ev.IsQuiz) throw new BusinessRuleException("This event is not a quiz.");

        var groups = registration.Groups.Select(g => g.EventGroup)
            .Where(g => g.IsActive && !string.IsNullOrEmpty(g.QuizContestCode)).ToList();
        var group = request.GroupId is { } groupId
            ? groups.SingleOrDefault(g => g.EventGroupId == groupId)
            : groups.Count == 1 ? groups[0] : null;
        if (group is null)
            throw new RequestValidationException("groupId", groups.Count == 0
                ? "The quiz for this member's group is not ready yet. Please contact the organisers."
                : "Choose the group to play.");

        switch (Status(ev, clock.NowInIndia()))
        {
            case QuizStatuses.Upcoming:
                throw new BusinessRuleException($"The quiz starts at {ev.QuizStartTime:h:mm tt} on {ev.EventDate:dd-MM-yyyy}. "
                                                + "Everyone starts at the same time - please come back then.");
            case QuizStatuses.Ended:
                throw new BusinessRuleException("The quiz has ended. Results are announced by the organisers.");
        }
        if (!iqExplore.IsConfigured)
            throw new ServiceUnavailableException("The quiz is not available right now. Please try again in a few minutes.");

        var link = await db.IqExploreLinks.SingleOrDefaultAsync(l => l.RegistrationId == registrationId, ct)
                   ?? await LinkAsync(member, request, ct);

        IqExploreSession session;
        try
        {
            session = await iqExplore.StartSessionAsync(group.QuizContestCode!,
                new IqExploreSessionRequest(registrationId, registration.RegistrationNumber, group.Name), ct);
        }
        catch (IqExploreException e)
        {
            throw e.Code switch
            {
                IqExploreErrorCodes.ContestNotStarted => new BusinessRuleException("The quiz has not started yet. Please try again in a moment."),
                IqExploreErrorCodes.ContestEnded => new BusinessRuleException("The quiz has ended. Results are announced by the organisers."),
                IqExploreErrorCodes.AlreadySubmitted => new BusinessRuleException($"{member.FullName} has already played this quiz. Each member plays once."),
                IqExploreErrorCodes.ContestFull => new BusinessRuleException("The quiz is full."),
                _ => Unavailable(e),
            };
        }
        catch (IqExploreUnavailableException e)
        {
            throw Unavailable(e);
        }

        if (!Uri.TryCreate(session.PlayUrl, UriKind.Absolute, out var playUrl)
            || (playUrl.Scheme != Uri.UriSchemeHttps && !playUrl.IsLoopback))
        {
            logger.LogWarning("IQ Explore sent a play link that is not https for {RegistrationId}", registrationId);
            throw Unavailable(null);
        }

        audit.Add(AuditActions.QuizStarted, "EventRegistration", registration.RegistrationNumber,
            $"{registrationId} started quiz {ev.Code} / {group.Name} (IQ Explore contest {group.QuizContestCode}, user {link.IqExploreUserId})");
        await db.SaveChangesAsync(ct);
        return new QuizSessionDto(playUrl.AbsoluteUri, session.ExpiresAt, MobileNumber.Mask(link.MobileNumber));
    }

    /// <summary>
    /// The first quiz of a member: chooses the member's mobile number (the one asked for, verified; else the member's own
    /// number; else the account's), makes sure no other member plays with it, and has IQ Explore link or create the user.
    /// </summary>
    private async Task<IqExploreLink> LinkAsync(Entities.Members.Member member, StartQuizRequest request, CancellationToken ct)
    {
        var accountMobile = member.Account.MobileNumber;
        string mobile;
        if (!string.IsNullOrWhiteSpace(request.MobileNumber))
        {
            if (!MobileNumber.TryNormalize(request.MobileNumber, out mobile))
                throw new RequestValidationException("mobileNumber", "Please enter a valid mobile number (with the country code outside India).");
            if (mobile != accountMobile && mobile != member.MobileNumber)
            {
                var since = clock.GetUtcNow().UtcDateTime - VerificationPurposes.MemberMobileProofLifetime;
                var verified = request.MobileVerificationId is { } challengeId && await db.PhoneVerificationChallenges.AnyAsync(c =>
                    c.ChallengeId == challengeId && c.Purpose == VerificationPurposes.MemberMobile && c.AccountId == member.AccountId
                    && c.MobileNumber == mobile && c.VerifiedDate != null && c.VerifiedDate >= since, ct);
                if (!verified)
                    throw new RequestValidationException("mobileNumber", "Please verify this mobile number with the code sent to it.");
            }
        }
        else
        {
            mobile = member.MobileNumber ?? accountMobile;
        }

        var other = await db.IqExploreLinks.AsNoTracking()
            .Where(l => l.MobileNumber == mobile && l.RegistrationId != member.RegistrationId)
            .Select(l => new { l.Member.FullName, l.Member.AccountId })
            .FirstOrDefaultAsync(ct);
        if (other is not null)
            throw new RequestValidationException("mobileNumber", other.AccountId == member.AccountId
                ? $"{other.FullName} already plays quizzes with {MobileNumber.Mask(mobile)}. Each member plays with their own mobile number - enter {member.FullName}'s own number."
                : $"{MobileNumber.Mask(mobile)} is already used for quizzes by another member. Enter {member.FullName}'s own mobile number.");

        var age = AgeCalculator.AgeOn(member.DateOfBirth, clock.TodayInIndia());
        var isMinor = age < registrationOptions.Value.GuardianConsentRequiredBelowAge;
        IqExploreUser user;
        try
        {
            user = await iqExplore.UpsertUserAsync(new IqExploreUserRequest(member.RegistrationId, member.FullName, mobile,
                member.Email, member.DateOfBirth, member.Gender.Name, isMinor, isMinor ? accountMobile : null, member.Temple.Name), ct);
        }
        catch (IqExploreException e) when (e.Code is IqExploreErrorCodes.MobileLinkedToAnotherPvsId or IqExploreErrorCodes.MobileNotAllowed)
        {
            throw new RequestValidationException("mobileNumber",
                $"{MobileNumber.Mask(mobile)} cannot be used for this member's quizzes. Enter {member.FullName}'s own mobile number.");
        }
        catch (IqExploreException e) when (e.Code == IqExploreErrorCodes.PvsIdChanged)
        {
            // IQ Explore has this PVS ID linked to someone else (e.g. after a test-data reset).
            logger.LogWarning("IQ Explore has {RegistrationId} linked to a different person", member.RegistrationId);
            throw new BusinessRuleException("This member's quiz account needs to be checked by the organisers. Please contact them.");
        }
        catch (IqExploreException e)
        {
            throw Unavailable(e);
        }
        catch (IqExploreUnavailableException e)
        {
            throw Unavailable(e);
        }

        // IQ Explore keeps the number a PVS ID was first linked with.
        if (user.MobileNumber is { } theirs && MobileNumber.TryNormalize(theirs, out var normalized)) mobile = normalized;

        var now = clock.GetUtcNow().UtcDateTime;
        if (!string.IsNullOrWhiteSpace(request.MobileNumber) && mobile != accountMobile && member.MobileNumber != mobile)
        {
            // The member's own (verified) number from now on.
            member.MobileNumber = mobile;
            member.MobileVerifiedDate = now;
        }

        var link = new IqExploreLink
        {
            RegistrationId = member.RegistrationId,
            MobileNumber = mobile,
            IqExploreUserId = user.UserId,
            IqExploreUserCode = user.UserCode,
            CreatedInIqExplore = user.Created,
            LinkedDate = now,
        };
        db.IqExploreLinks.Add(link);
        audit.Add(AuditActions.IqExploreLinked, "Member", member.RegistrationId,
            $"IQ Explore user {user.UserId} ({(user.Created ? "created" : "existing user linked")}) with {MobileNumber.Mask(mobile)}");
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException e)
        {
            logger.LogWarning(e, "Saving the IQ Explore link of {RegistrationId} failed", member.RegistrationId);
            throw new ConflictException("This mobile number or IQ Explore user is already linked to another member. Please try again or use another number.");
        }
        return link;
    }

    private ServiceUnavailableException Unavailable(Exception? e)
    {
        if (e is not null) logger.LogWarning(e, "IQ Explore quiz request failed");
        return new ServiceUnavailableException("The quiz is not available right now. Please try again in a few minutes.");
    }
}
