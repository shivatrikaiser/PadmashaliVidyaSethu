using System.Net;
using System.Net.Http.Json;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Services.Quiz;
using PadmashaliVidyaSetu.Api.Tests.Infrastructure;

namespace PadmashaliVidyaSetu.Api.Tests.Integration;

/// <summary>Quiz events powered by IQ Explore (a fake one, see <see cref="FakeIqExplore"/>).</summary>
[Collection(ApiCollection.Name)]
public sealed class QuizApiTests(PvsApiFactory factory)
{
    private const string AdminUrl = "/api/v1/admin/events";
    private static readonly TimeSpan India = TimeSpan.FromHours(5.5);
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.UtcNow.Add(India));

    private static string NewCode() => "Q" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();

    /// <summary>An IQ Explore contest starting on <paramref name="day"/> at <paramref name="start"/> India time.</summary>
    private string AddContest(DateOnly day, TimeOnly start, TimeOnly end)
    {
        var code = "PVSQ-" + Guid.NewGuid().ToString("N")[..6];
        factory.IqExplore.Contests[code] = new IqExploreContest(code, "PVS Quiz",
            new DateTimeOffset(day.ToDateTime(start), India), new DateTimeOffset(day.ToDateTime(end), India), "Scheduled");
        return code;
    }

    private static Dictionary<string, object?> QuizEvent(DateOnly day, string start, string end, params object[] groups) => new()
    {
        ["code"] = NewCode(),
        ["title"] = "Quiz 2026",
        ["eventDate"] = day.ToString("yyyy-MM-dd"),
        ["ageAsOnDate"] = day.ToString("yyyy-MM-dd"),
        ["registrationOpensDate"] = Today.AddDays(-1).ToString("yyyy-MM-dd"),
        ["registrationClosesDate"] = day.ToString("yyyy-MM-dd"),
        ["maxGroupsPerMember"] = 1,
        ["isPublished"] = true,
        ["isActive"] = true,
        ["isQuiz"] = true,
        ["quizStartTime"] = start,
        ["quizEndTime"] = end,
        ["groups"] = groups,
    };

    private static object Group(string name, int min, int max, string? contest) =>
        new { name, minAge = min, maxAge = max, quizContestCode = contest };

    private static async Task<T> DataAsync<T>(HttpResponseMessage response)
    {
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Envelope<T>>())!.Data!;
    }

    private static async Task<List<ErrorItem>> ErrorsAsync(HttpResponseMessage response, HttpStatusCode expected)
    {
        Assert.Equal(expected, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Envelope<object>>())!.Errors;
    }

    private static Task<HttpResponseMessage> StartAsync(HttpClient client, string member, int eventId, object? body = null) =>
        client.PostAsJsonAsync($"/api/v1/members/{member}/events/{eventId}/quiz/start", body ?? new { });

    private static async Task<MemberEventDto> FindAsync(HttpClient client, string member, int eventId) =>
        (await client.GetFromJsonAsync<Envelope<List<MemberEventDto>>>($"/api/v1/members/{member}/events"))!.Data!
            .Single(e => e.EventId == eventId);

    [Fact]
    public async Task EachMember_PlaysAsTheirOwnIqExploreUser_WithTheirOwnMobileNumber()
    {
        var (admin, _) = await factory.CreateAdminClientAsync();
        var juniors = AddContest(Today, new TimeOnly(0, 0), new TimeOnly(23, 59, 59));
        var seniors = AddContest(Today, new TimeOnly(0, 0), new TimeOnly(23, 59, 59));
        var ev = await DataAsync<AdminEventDto>(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(Today, "00:00:00", "23:59:59",
            Group("Juniors", 5, 17, juniors), Group("Seniors", 18, 100, seniors))));
        Assert.True(ev.IsQuiz);
        Assert.Equal(new TimeOnly(0, 0), ev.QuizStartTime);
        Assert.Equal([juniors, seniors], ev.Groups.Select(g => g.QuizContestCode));

        // One family sharing the account's mobile number: a girl (14) and an adult.
        var accountMobile = PvsApiFactory.NewMobileNumber();
        var family = await factory.CreateSignedInClientAsync(accountMobile);
        var girl = await PvsApiFactory.RegisterMemberAsync(family, RegistrationRequests.Student("Quiz Girl"));
        var adult = await PvsApiFactory.RegisterMemberAsync(family, RegistrationRequests.Adult(RegistrationRequests.StatusWorking, "Quiz Adult"));
        foreach (var (member, group) in new[] { (girl, "Juniors"), (adult, "Seniors") })
        {
            var groupId = ev.Groups.Single(g => g.Name == group).Id;
            Assert.True((await family.PutAsJsonAsync($"/api/v1/members/{member}/events/{ev.Id}/registration",
                new { groupIds = new[] { groupId } })).IsSuccessStatusCode);
        }

        var seen = await FindAsync(family, girl, ev.Id);
        Assert.Equal(QuizStatuses.Live, seen.Quiz!.Status);
        Assert.Null(seen.Quiz.PlaysAsMobile);
        Assert.True(seen.Groups.Single().HasQuiz);

        // The girl plays first, with the account's number: IQ Explore creates her user (a minor, guardian = account).
        var session = await DataAsync<QuizSessionDto>(await StartAsync(family, girl, ev.Id));
        Assert.StartsWith("https://quiz.iqexplore.test/play/pvs?token=", session.PlayUrl);
        var girlUser = factory.IqExplore.UserRequests.Single(r => r.PvsReferenceId == girl);
        Assert.Equal("+91" + accountMobile, girlUser.MobileNumber);
        Assert.True(girlUser.IsMinor);
        Assert.Equal("+91" + accountMobile, girlUser.GuardianMobileNumber);
        Assert.Contains(factory.IqExplore.Sessions, s => s.ContestCode == juniors && s.Request.PvsReferenceId == girl
                                                         && s.Request.EventRegistrationNumber.StartsWith(ev.Code + "-"));
        Assert.EndsWith(accountMobile[^4..], (await FindAsync(family, girl, ev.Id)).Quiz!.PlaysAsMobile);

        // The adult cannot use the same number: they need their own, verified with a code.
        var errors = await ErrorsAsync(await StartAsync(family, adult, ev.Id), HttpStatusCode.BadRequest);
        Assert.Contains(errors, e => e.Field == "mobileNumber" && e.Message.Contains("Quiz Girl"));

        var ownMobile = PvsApiFactory.NewMobileNumber();
        var unverified = await ErrorsAsync(await StartAsync(family, adult, ev.Id, new { mobileNumber = ownMobile }), HttpStatusCode.BadRequest);
        Assert.Contains(unverified, e => e.Field == "mobileNumber");

        var issued = await family.PostAsJsonAsync("/api/v1/members/mobile-verifications", new { mobileNumber = ownMobile });
        var challenge = (await issued.Content.ReadFromJsonAsync<Envelope<ChallengeData>>())!.Data!;
        Assert.True((await family.PostAsJsonAsync("/api/v1/members/mobile-verifications/verify",
            new { challengeId = challenge.ChallengeId, code = challenge.DevelopmentCode })).IsSuccessStatusCode);
        var adultSession = await DataAsync<QuizSessionDto>(await StartAsync(family, adult, ev.Id,
            new { mobileNumber = ownMobile, mobileVerificationId = challenge.ChallengeId }));
        Assert.EndsWith(ownMobile[^4..], adultSession.PlaysAsMobile);
        Assert.Equal("+91" + ownMobile, factory.IqExplore.UserRequests.Single(r => r.PvsReferenceId == adult).MobileNumber);
        var profile = (await family.GetFromJsonAsync<Envelope<MemberProfileDto>>($"/api/v1/members/{adult}"))!.Data!;
        Assert.Equal("+91" + ownMobile, profile.MobileNumber);

        // Later starts reuse the link (no new IQ Explore user); once played, IQ Explore says so.
        await DataAsync<QuizSessionDto>(await StartAsync(family, girl, ev.Id));
        Assert.Single(factory.IqExplore.UserRequests, r => r.PvsReferenceId == girl);
        factory.IqExplore.Results[(juniors, girl)] = new IqExploreResult(girl, 18, 20, 18, 20, 240, DateTimeOffset.UtcNow, 1);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await StartAsync(family, girl, ev.Id)).StatusCode);

        // The admin sees IQ Explore's scores with the PVS members and their event registration numbers.
        var results = await DataAsync<List<AdminQuizContestResultsDto>>(await admin.GetAsync($"{AdminUrl}/{ev.Id}/quiz-results"));
        var row = results.Single(r => r.ContestCode == juniors).Results.Single();
        Assert.Equal(("Quiz Girl", 18m, 1), (row.FullName, row.Score, row.Rank));
        Assert.StartsWith(ev.Code + "-", row.RegistrationNumber);
        Assert.Empty(results.Single(r => r.ContestCode == seniors).Results);
    }

    [Fact]
    public async Task MobileNumberOfAnotherMembersIqExploreUser_IsRefused_ButAnUnlinkedIqExploreUserIsLinked()
    {
        var (admin, _) = await factory.CreateAdminClientAsync();
        var contest = AddContest(Today, new TimeOnly(0, 0), new TimeOnly(23, 59, 59));
        var ev = await DataAsync<AdminEventDto>(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(Today, "00:00:00", "23:59:59",
            Group("Everyone", 5, 100, contest))));

        // Someone who already uses IQ Explore with this number (no PVS ID yet): their user is linked, not duplicated.
        var mobile = PvsApiFactory.NewMobileNumber();
        factory.IqExplore.UsersByMobile["+91" + mobile] = (42, null);
        var client = await factory.CreateSignedInClientAsync(mobile);
        var member = await PvsApiFactory.RegisterMemberAsync(client, RegistrationRequests.Adult(RegistrationRequests.StatusWorking));
        Assert.True((await client.PutAsJsonAsync($"/api/v1/members/{member}/events/{ev.Id}/registration",
            new { groupIds = new[] { ev.Groups[0].Id } })).IsSuccessStatusCode);
        await DataAsync<QuizSessionDto>(await StartAsync(client, member, ev.Id));
        Assert.Equal(member, factory.IqExplore.UsersByMobile["+91" + mobile].PvsReferenceId);
        var link = await factory.WithDbAsync(db => Task.FromResult(db.IqExploreLinks.Single(l => l.RegistrationId == member)));
        Assert.Equal((42, false), (link.IqExploreUserId, link.CreatedInIqExplore));

        // A number IQ Explore already links to another PVS ID (not known to PVS) is refused.
        var other = PvsApiFactory.NewMobileNumber();
        factory.IqExplore.UsersByMobile["+91" + other] = (43, "PVS-99-9999");
        var second = await factory.CreateSignedInClientAsync(other);
        var secondMember = await PvsApiFactory.RegisterMemberAsync(second, RegistrationRequests.Adult(RegistrationRequests.StatusWorking));
        Assert.True((await second.PutAsJsonAsync($"/api/v1/members/{secondMember}/events/{ev.Id}/registration",
            new { groupIds = new[] { ev.Groups[0].Id } })).IsSuccessStatusCode);
        var errors = await ErrorsAsync(await StartAsync(second, secondMember, ev.Id), HttpStatusCode.BadRequest);
        Assert.Contains(errors, e => e.Field == "mobileNumber");
    }

    [Fact]
    public async Task Publishing_ChecksTheContestsWithIqExplore_AndTheQuizStartsForEveryoneAtTheSameTime()
    {
        var (admin, _) = await factory.CreateAdminClientAsync();
        var day = Today.AddDays(3);
        var contest = AddContest(day, new TimeOnly(10, 0), new TimeOnly(11, 0));

        var unknown = await ErrorsAsync(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(day, "10:00:00", "10:15:00",
            Group("Everyone", 5, 100, "NO-SUCH-CONTEST"))), HttpStatusCode.BadRequest);
        Assert.Contains(unknown, e => e.Field == "groups[0].quizContestCode" && e.Message.Contains("no contest"));

        var otherTime = await ErrorsAsync(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(day, "09:30:00", "10:15:00",
            Group("Everyone", 5, 100, contest))), HttpStatusCode.BadRequest);
        Assert.Contains(otherTime, e => e.Field == "groups[0].quizContestCode" && e.Message.Contains("10:00 AM"));

        var noCode = await ErrorsAsync(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(day, "10:00:00", "09:00:00",
            Group("Everyone", 5, 100, null))), HttpStatusCode.BadRequest);
        Assert.Contains(noCode, e => e.Field == "groups[0].quizContestCode");
        Assert.Contains(noCode, e => e.Field == "quizEndTime");

        var ev = await DataAsync<AdminEventDto>(await admin.PostAsJsonAsync(AdminUrl, QuizEvent(day, "10:00:00", "10:15:00",
            Group("Everyone", 5, 100, contest))));

        // Before the start time nobody can start.
        var client = await factory.CreateSignedInClientAsync();
        var member = await PvsApiFactory.RegisterMemberAsync(client, RegistrationRequests.Adult(RegistrationRequests.StatusWorking));
        Assert.True((await client.PutAsJsonAsync($"/api/v1/members/{member}/events/{ev.Id}/registration",
            new { groupIds = new[] { ev.Groups[0].Id } })).IsSuccessStatusCode);
        var seen = await FindAsync(client, member, ev.Id);
        Assert.Equal((QuizStatuses.Upcoming, new TimeOnly(10, 0)), (seen.Quiz!.Status, seen.Quiz.StartTime));
        var early = await StartAsync(client, member, ev.Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, early.StatusCode);
        Assert.Contains("same time", await early.Content.ReadAsStringAsync());

        // Not a quiz any more: quiz settings and codes are cleared.
        var plain = QuizEvent(day, "10:00:00", "10:15:00", new { id = ev.Groups[0].Id, name = "Everyone", minAge = 5, maxAge = 100, quizContestCode = contest });
        plain["code"] = ev.Code;
        plain["isQuiz"] = false;
        var saved = await DataAsync<AdminEventDto>(await admin.PutAsJsonAsync($"{AdminUrl}/{ev.Id}", plain));
        Assert.False(saved.IsQuiz);
        Assert.Null(saved.QuizStartTime);
        Assert.Null(saved.Groups[0].QuizContestCode);
        Assert.Null((await FindAsync(client, member, ev.Id)).Quiz);
    }
}
