using System.Text;
using Microsoft.EntityFrameworkCore;
using PadmashaliVidyaSetu.Api.Common;
using PadmashaliVidyaSetu.Api.Data;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Entities.Compliance;
using PadmashaliVidyaSetu.Api.Entities.Events;
using PadmashaliVidyaSetu.Api.Logging;
using PadmashaliVidyaSetu.Api.Services.Admin;
using PadmashaliVidyaSetu.Api.Services.Quiz;

namespace PadmashaliVidyaSetu.Api.Services.Events;

public interface IAdminEventService
{
    Task<IReadOnlyList<AdminEventRowDto>> ListAsync(CancellationToken ct);
    Task<AdminEventDto> GetAsync(int id, CancellationToken ct);
    Task<AdminEventDto> SaveAsync(int? id, SaveEventRequest request, CancellationToken ct);
    Task<IReadOnlyList<AdminEventRegistrationDto>> RegistrationsAsync(int id, CancellationToken ct);
    Task<(byte[] Csv, string Code)> ExportRegistrationsCsvAsync(int id, CancellationToken ct);
    Task<IReadOnlyList<AdminQuizContestResultsDto>> QuizResultsAsync(int id, CancellationToken ct);
}

/// <summary>Events and their age / gender groups (admin portal), and the registrations received.</summary>
public sealed class AdminEventService(AppDbContext db, IAuditLogger audit, IIqExploreClient iqExplore) : IAdminEventService
{
    public const int MaxGroups = 50;

    public async Task<IReadOnlyList<AdminEventRowDto>> ListAsync(CancellationToken ct) =>
        await db.Events.AsNoTracking()
            .OrderByDescending(e => e.EventDate).ThenBy(e => e.Title)
            .Select(e => new AdminEventRowDto(e.EventId, e.Code, e.Title, e.EventDate, e.RegistrationOpensDate,
                e.RegistrationClosesDate, e.IsPublished, e.IsActive, e.Groups.Count(g => g.IsActive),
                db.EventRegistrations.Count(r => r.EventId == e.EventId && r.IsActive), e.IsQuiz))
            .ToListAsync(ct);

    public async Task<AdminEventDto> GetAsync(int id, CancellationToken ct)
    {
        var e = await db.Events.AsNoTracking()
            .Include(x => x.Groups.Where(g => g.IsActive).OrderBy(g => g.DisplayOrder)).ThenInclude(g => g.Gender)
            .SingleOrDefaultAsync(x => x.EventId == id, ct)
            ?? throw new NotFoundException("This event no longer exists.");

        var perGroup = await db.EventRegistrationGroups.AsNoTracking()
            .Where(g => g.EventRegistration.EventId == id && g.EventRegistration.IsActive)
            .GroupBy(g => g.EventGroupId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(g => g.Key, g => g.Count, ct);
        var total = await db.EventRegistrations.CountAsync(r => r.EventId == id && r.IsActive, ct);

        return new AdminEventDto(e.EventId, e.Code, e.Title, e.Description, e.Venue, e.EventDate, e.AgeAsOnDate,
            e.RegistrationOpensDate, e.RegistrationClosesDate, e.MaxGroupsPerMember, e.IsPublished, e.IsActive, total,
            e.Groups.Select(g => new AdminEventGroupDto(g.EventGroupId, g.Name, g.MinAge, g.MaxAge, g.GenderId, g.Gender?.Name,
                g.Capacity, perGroup.GetValueOrDefault(g.EventGroupId), g.QuizContestCode)).ToList(),
            e.ModifiedDate ?? e.CreatedDate, e.ModifiedBy ?? e.CreatedBy, e.IsQuiz, e.QuizStartTime, e.QuizEndTime);
    }

    /// <summary>Adds (<paramref name="id"/> null) or updates an event; the groups in the request replace its groups.</summary>
    public async Task<AdminEventDto> SaveAsync(int? id, SaveEventRequest request, CancellationToken ct)
    {
        var errors = new List<ApiError>();
        var code = request.Code.Tidy().ToUpperInvariant();
        if (code.Length is < 2 or > Event.MaxCodeLength || code.Any(c => c is not (>= 'A' and <= 'Z' or >= '0' and <= '9')))
            errors.Add(new("code", $"Use 2 to {Event.MaxCodeLength} letters and digits, no spaces, e.g. SPORTS26."));
        var title = Text(request.Title, "title", Event.MaxTitleLength, errors);
        if (title is null) errors.Add(new("title", "Enter the event name."));
        var description = Description(request.Description, errors);
        var venue = Text(request.Venue, "venue", Event.MaxVenueLength, errors);

        if (request.EventDate is null) errors.Add(new("eventDate", "Enter the event date."));
        if (request.AgeAsOnDate is null) errors.Add(new("ageAsOnDate", "Enter the date ages are worked out on."));
        if (request.RegistrationOpensDate is null) errors.Add(new("registrationOpensDate", "Enter the date registration opens."));
        if (request.RegistrationClosesDate is null) errors.Add(new("registrationClosesDate", "Enter the date registration closes."));
        else if (request.RegistrationOpensDate > request.RegistrationClosesDate)
            errors.Add(new("registrationClosesDate", "Registration must close on or after the day it opens."));
        else if (request.RegistrationClosesDate > request.EventDate)
            errors.Add(new("registrationClosesDate", "Registration must close on or before the event date."));
        if (request.MaxGroupsPerMember is < 1 or > MaxGroups)
            errors.Add(new("maxGroupsPerMember", $"Use a number from 1 to {MaxGroups}."));

        var groups = request.Groups ?? [];
        if (groups.Count > MaxGroups) errors.Add(new("groups", $"At most {MaxGroups} groups."));
        if (request.IsPublished && groups.Count == 0) errors.Add(new("groups", "Add at least one group before publishing."));
        var genderIds = await db.Genders.Select(g => g.Id).ToListAsync(ct);
        for (var i = 0; i < groups.Count; i++)
        {
            var g = groups[i];
            var field = $"groups[{i}]";
            if (Text(g.Name, field + ".name", EventGroup.MaxNameLength, errors) is null)
                errors.Add(new(field + ".name", "Enter the group name."));
            if (g.MinAge is null or < 0 or > 120) errors.Add(new(field + ".minAge", "Enter an age from 0 to 120."));
            if (g.MaxAge is null or < 0 or > 120) errors.Add(new(field + ".maxAge", "Enter an age from 0 to 120."));
            else if (g.MinAge > g.MaxAge) errors.Add(new(field + ".maxAge", "Max age must be at least the min age."));
            if (g.GenderId is { } genderId && !genderIds.Contains(genderId)) errors.Add(new(field + ".genderId", "Choose a gender from the list."));
            if (g.Capacity is < 1 or > 100_000) errors.Add(new(field + ".capacity", "Leave empty for no limit, or enter at least 1."));
            if (request.IsQuiz && !IsContestCode(g.QuizContestCode.Tidy()))
                errors.Add(new(field + ".quizContestCode", $"Enter the IQ Explore contest code (letters, digits, - or _, at most {EventGroup.MaxContestCodeLength})."));
        }
        if (request.IsQuiz)
        {
            if (request.QuizStartTime is null) errors.Add(new("quizStartTime", "Enter the time the quiz starts."));
            if (request.QuizEndTime is null) errors.Add(new("quizEndTime", "Enter the last time members can start."));
            else if (request.QuizStartTime >= request.QuizEndTime) errors.Add(new("quizEndTime", "Must be after the start time."));
        }
        if (groups.Where(g => g.Id is not null).GroupBy(g => g.Id).Any(x => x.Count() > 1))
            errors.Add(new("groups", "A group appears twice."));
        if (errors.Count > 0) throw new RequestValidationException(errors);

        if (await db.Events.AnyAsync(e => e.Code == code && e.EventId != id, ct))
            throw new RequestValidationException("code", "Another event already uses this code.");
        if (request is { IsQuiz: true, IsPublished: true, IsActive: true }) await CheckContestsAsync(request, groups, ct);

        Event ev;
        if (id is null)
        {
            ev = new Event();
            db.Events.Add(ev);
        }
        else
        {
            ev = await db.Events.Include(e => e.Groups).SingleOrDefaultAsync(e => e.EventId == id, ct)
                 ?? throw new NotFoundException("This event no longer exists.");
            if (ev.Code != code && ev.LastRegistrationNumber > 0)
                throw new RequestValidationException("code", "The code cannot change once members have registered (it is part of their numbers).");
        }

        ev.Code = code;
        ev.Title = title!;
        ev.Description = description;
        ev.Venue = venue;
        ev.EventDate = request.EventDate!.Value;
        ev.AgeAsOnDate = request.AgeAsOnDate!.Value;
        ev.RegistrationOpensDate = request.RegistrationOpensDate!.Value;
        ev.RegistrationClosesDate = request.RegistrationClosesDate!.Value;
        ev.MaxGroupsPerMember = request.MaxGroupsPerMember;
        ev.IsPublished = request.IsPublished;
        ev.IsActive = request.IsActive;
        ev.IsQuiz = request.IsQuiz;
        ev.QuizStartTime = request.IsQuiz ? request.QuizStartTime : null;
        ev.QuizEndTime = request.IsQuiz ? request.QuizEndTime : null;
        await SyncGroupsAsync(ev, groups, ct);

        audit.Add(AuditActions.EventSaved, "Event", id?.ToString(),
            $"{(id is null ? "added" : "updated")} event {code} '{ev.Title}' ({groups.Count} groups, "
            + $"{(ev.IsActive ? ev.IsPublished ? "published" : "draft" : "cancelled")})");
        await db.SaveChangesAsync(ct);
        return await GetAsync(ev.EventId, ct);
    }

    /// <summary>
    /// Updates groups by id, adds new ones, removes the rest. A group with registrations is never deleted: removing it
    /// is refused while active registrations use it, otherwise it is only hidden (kept for the records).
    /// </summary>
    private async Task SyncGroupsAsync(Event ev, IReadOnlyList<SaveEventGroupRequest> groups, CancellationToken ct)
    {
        var keep = groups.Where(g => g.Id is not null).Select(g => g.Id!.Value).ToHashSet();
        foreach (var removed in ev.Groups.Where(g => g.IsActive && !keep.Contains(g.EventGroupId)).ToList())
        {
            var used = db.EventRegistrationGroups.Where(r => r.EventGroupId == removed.EventGroupId);
            if (await used.AnyAsync(r => r.EventRegistration.IsActive, ct))
                throw new BusinessRuleException($"\"{removed.Name}\" has registrations, so it cannot be removed. Change it instead.");
            if (await used.AnyAsync(ct)) removed.IsActive = false;
            else ev.Groups.Remove(removed);
        }

        for (var i = 0; i < groups.Count; i++)
        {
            var request = groups[i];
            EventGroup group;
            if (request.Id is { } groupId)
            {
                group = ev.Groups.SingleOrDefault(g => g.EventGroupId == groupId && g.IsActive)
                        ?? throw new NotFoundException("A group of this event no longer exists. Reload the page.");
            }
            else
            {
                group = new EventGroup();
                ev.Groups.Add(group);
            }
            group.Name = request.Name.Tidy();
            group.MinAge = request.MinAge!.Value;
            group.MaxAge = request.MaxAge!.Value;
            group.GenderId = request.GenderId;
            group.Capacity = request.Capacity;
            group.QuizContestCode = ev.IsQuiz ? request.QuizContestCode.Tidy() : null;
            group.DisplayOrder = i;
        }
    }

    public async Task<IReadOnlyList<AdminEventRegistrationDto>> RegistrationsAsync(int id, CancellationToken ct)
    {
        if (!await db.Events.AnyAsync(e => e.EventId == id, ct)) throw new NotFoundException("This event no longer exists.");
        var rows = await db.EventRegistrations.AsNoTracking()
            .Where(r => r.EventId == id)
            .OrderBy(r => r.RegistrationNumber)
            .Select(r => new
            {
                r.RegistrationNumber, r.RegistrationId, r.Member.FullName, Gender = r.Member.Gender.Name, r.AgeOnAgeAsOnDate,
                Groups = r.Groups.OrderBy(g => g.EventGroup.DisplayOrder).Select(g => g.EventGroup.Name).ToList(),
                Temple = r.Member.Temple.Name, Mobile = r.Member.Account.MobileNumber,
                r.IsActive, r.RegisteredDate, r.CancelledDate,
            })
            .ToListAsync(ct);
        return rows.Select(r => new AdminEventRegistrationDto(r.RegistrationNumber, r.RegistrationId, r.FullName, r.Gender,
            r.AgeOnAgeAsOnDate, r.Groups, r.Temple, r.Mobile, r.IsActive, r.RegisteredDate, r.CancelledDate)).ToList();
    }

    public async Task<(byte[] Csv, string Code)> ExportRegistrationsCsvAsync(int id, CancellationToken ct)
    {
        var code = await db.Events.Where(e => e.EventId == id).Select(e => e.Code).SingleOrDefaultAsync(ct)
                   ?? throw new NotFoundException("This event no longer exists.");
        var rows = await RegistrationsAsync(id, ct);

        var csv = new StringBuilder();
        csv.AppendLine(string.Join(',', "Event Registration No", "Member Registration ID", "Full Name", "Gender", "Age",
            "Groups", "Temple", "Mobile", "Status", "Registered (UTC)", "Cancelled (UTC)"));
        foreach (var r in rows)
        {
            csv.AppendLine(string.Join(',', new object?[]
            {
                r.RegistrationNumber, r.RegistrationId, r.FullName, r.Gender, r.Age, string.Join("; ", r.Groups), r.Temple,
                r.Mobile, r.IsActive ? "Registered" : "Cancelled", r.RegisteredDate.ToString("yyyy-MM-dd HH:mm"),
                r.CancelledDate?.ToString("yyyy-MM-dd HH:mm"),
            }.Select(AdminMemberService.CsvField)));
        }

        audit.Add(AuditActions.EventRegistrationsExported, "Event", id.ToString(), $"{code}: {rows.Count} rows");
        await db.SaveChangesAsync(ct);
        // UTF-8 with BOM so Excel shows Kannada names correctly.
        return ([.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())], code);
    }

    private static bool IsContestCode(string code) =>
        code.Length is >= 1 and <= EventGroup.MaxContestCodeLength
        && code.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_');

    /// <summary>
    /// Before a quiz is published: every group's contest exists in IQ Explore and starts on the event date at the quiz
    /// start time (the same moment for everyone), and members cannot start after the contest ends.
    /// </summary>
    private async Task CheckContestsAsync(SaveEventRequest request, IReadOnlyList<SaveEventGroupRequest> groups, CancellationToken ct)
    {
        if (!iqExplore.IsConfigured)
            throw new RequestValidationException("isQuiz", "Quizzes are not set up on this server yet (IQ Explore settings), so a quiz cannot be published.");

        var errors = new List<ApiError>();
        var checkedCodes = new Dictionary<string, IqExploreContest?>(StringComparer.OrdinalIgnoreCase);
        var starts = request.EventDate!.Value.ToDateTime(request.QuizStartTime!.Value);
        var lastStart = request.EventDate!.Value.ToDateTime(request.QuizEndTime!.Value);
        for (var i = 0; i < groups.Count; i++)
        {
            var code = groups[i].QuizContestCode.Tidy();
            var field = $"groups[{i}].quizContestCode";
            if (!checkedCodes.TryGetValue(code, out var contest))
            {
                try
                {
                    contest = await iqExplore.GetContestAsync(code, ct);
                }
                catch (Exception e) when (e is IqExploreException or IqExploreUnavailableException)
                {
                    throw new ServiceUnavailableException("IQ Explore could not be reached to check the contest codes. Please try again.");
                }
                checkedCodes[code] = contest;
            }

            if (contest is null)
                errors.Add(new(field, "IQ Explore has no contest with this code."));
            else if (contest.StartsAt.InIndia() != starts)
                errors.Add(new(field, $"This contest starts at {contest.StartsAt.InIndia():dd-MM-yyyy h:mm tt} in IQ Explore. Use the same date and start time here (or change the contest)."));
            else if (lastStart > contest.EndsAt.InIndia())
                errors.Add(new(field, $"This contest ends at {contest.EndsAt.InIndia():h:mm tt} in IQ Explore, before the last start time here."));
        }
        if (errors.Count > 0) throw new RequestValidationException(errors);
    }

    /// <summary>
    /// The scores IQ Explore keeps for each quiz group (contest), with the PVS members and their event registration
    /// numbers. A contest whose results cannot be read (not ended yet, IQ Explore unreachable) says why.
    /// </summary>
    public async Task<IReadOnlyList<AdminQuizContestResultsDto>> QuizResultsAsync(int id, CancellationToken ct)
    {
        var ev = await db.Events.AsNoTracking()
            .Include(e => e.Groups.Where(g => g.IsActive).OrderBy(g => g.DisplayOrder))
            .SingleOrDefaultAsync(e => e.EventId == id, ct)
            ?? throw new NotFoundException("This event no longer exists.");
        if (!ev.IsQuiz) throw new BusinessRuleException("This event is not a quiz.");

        var registrations = await db.EventRegistrations.AsNoTracking()
            .Where(r => r.EventId == id)
            .Select(r => new { r.RegistrationId, r.RegistrationNumber, r.Member.FullName })
            .ToDictionaryAsync(r => r.RegistrationId, ct);

        var result = new List<AdminQuizContestResultsDto>();
        foreach (var g in ev.Groups.Where(g => !string.IsNullOrEmpty(g.QuizContestCode)))
        {
            var code = g.QuizContestCode!;
            if (!iqExplore.IsConfigured)
            {
                result.Add(new(g.Name, code, null, "IQ Explore is not set up on this server.", []));
                continue;
            }
            try
            {
                var scores = await iqExplore.GetResultsAsync(code, ct);
                var rows = scores.Results
                    .OrderBy(r => r.Rank ?? int.MaxValue).ThenByDescending(r => r.Score).ThenBy(r => r.TimeTakenSeconds)
                    .Select(r =>
                    {
                        var reg = registrations.GetValueOrDefault(r.PvsReferenceId);
                        return new AdminQuizResultDto(r.Rank, reg?.RegistrationNumber, r.PvsReferenceId, reg?.FullName ?? "",
                            r.Score, r.MaxScore, r.CorrectAnswers, r.TotalQuestions, r.TimeTakenSeconds, r.SubmittedAt);
                    })
                    .ToList();
                result.Add(new(g.Name, code, scores.Status, null, rows));
            }
            catch (IqExploreException e) when (e.Code == IqExploreErrorCodes.ResultsNotReady)
            {
                result.Add(new(g.Name, code, null, "Results are available after the contest ends.", []));
            }
            catch (IqExploreException e) when (e.Code == IqExploreErrorCodes.ContestNotFound)
            {
                result.Add(new(g.Name, code, null, "IQ Explore has no contest with this code.", []));
            }
            catch (Exception e) when (e is IqExploreException or IqExploreUnavailableException)
            {
                result.Add(new(g.Name, code, null, "IQ Explore could not be reached. Please try again.", []));
            }
        }
        return result;
    }

    private static string? Text(string? value, string field, int max, List<ApiError> errors)
    {
        var text = value.Tidy();
        if (text.Length > max) errors.Add(new(field, $"At most {max} characters."));
        return text.Length == 0 ? null : text;
    }

    /// <summary>Lines kept (each tidied); more than one blank line in a row becomes one.</summary>
    private static string? Description(string? value, List<ApiError> errors)
    {
        var lines = (value ?? string.Empty).Replace("\r\n", "\n").Split('\n').Select(l => l.Tidy()).ToList();
        var text = string.Join('\n', lines.Where((l, i) => l.Length > 0 || (i > 0 && lines[i - 1].Length > 0))).Trim();
        if (text.Length > Event.MaxDescriptionLength)
            errors.Add(new("description", $"At most {Event.MaxDescriptionLength} characters."));
        return text.Length == 0 ? null : text;
    }
}
