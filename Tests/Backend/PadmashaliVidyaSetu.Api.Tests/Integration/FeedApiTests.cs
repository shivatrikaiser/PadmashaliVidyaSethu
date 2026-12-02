using System.Net;
using System.Net.Http.Json;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Tests.Infrastructure;

namespace PadmashaliVidyaSetu.Api.Tests.Integration;

[Collection(ApiCollection.Name)]
public sealed class FeedApiTests(PvsApiFactory factory)
{
    private const string AdminUrl = "/api/v1/admin/announcements";
    private const string FeedUrl = "/api/v1/feed";

    private static string Unique(string text) => $"{text} {Guid.NewGuid().ToString("N")[..6]}";

    /// <summary>India date, the same "today" the API uses.</summary>
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow.AddHours(5.5));

    private static async Task<AdminAnnouncementDto> SaveAsync(HttpClient admin, object request, int? id = null)
    {
        var response = id is null ? await admin.PostAsJsonAsync(AdminUrl, request) : await admin.PutAsJsonAsync($"{AdminUrl}/{id}", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<Envelope<AdminAnnouncementDto>>())!.Data!;
    }

    [Fact]
    public async Task Members_SeeWhatIsShowingToday_InTheRightList()
    {
        var (admin, _) = await factory.CreateAdminClientAsync();
        var news = Unique("Annual meeting");
        var scholarship = Unique("Merit scholarship");
        var later = Unique("Next month");
        var expired = Unique("Last week");
        var hidden = Unique("Hidden");

        var saved = await SaveAsync(admin, new
        {
            kind = "announcement", title = "  " + news + " ", body = "Line one\r\n\r\n\r\nLine two  ",
            linkUrl = "https://example.org/meeting",
        });
        Assert.Equal(Today, saved.PublishDate); // empty publish date = today
        Assert.Equal("Line one\n\nLine two", saved.Body);
        Assert.Null(saved.Category);
        await SaveAsync(admin, new { kind = "opportunity", category = "scholarship", title = scholarship, body = "Apply by 30 Nov.", expiryDate = Today.AddDays(5) });
        await SaveAsync(admin, new { kind = "announcement", title = later, body = "x", publishDate = Today.AddDays(3) });
        await SaveAsync(admin, new { kind = "announcement", title = expired, body = "x", publishDate = Today.AddDays(-9), expiryDate = Today.AddDays(-1) });
        await SaveAsync(admin, new { kind = "opportunity", category = "job", title = hidden, body = "x", isActive = false });

        var member = await factory.CreateSignedInClientAsync();
        var feed = (await member.GetFromJsonAsync<Envelope<FeedDto>>(FeedUrl))!.Data!;

        var a = Assert.Single(feed.Announcements, p => p.Title == news);
        Assert.Equal("https://example.org/meeting", a.LinkUrl);
        var o = Assert.Single(feed.Opportunities, p => p.Title == scholarship);
        Assert.Equal("scholarship", o.Category);
        Assert.Equal(Today.AddDays(5), o.ExpiryDate);
        Assert.DoesNotContain(feed.Opportunities, p => p.Title == news);
        Assert.DoesNotContain(feed.Announcements, p => p.Title == scholarship);
        foreach (var title in new[] { later, expired, hidden })
        {
            Assert.DoesNotContain(feed.Announcements, p => p.Title == title);
            Assert.DoesNotContain(feed.Opportunities, p => p.Title == title);
        }

        // Admins see everything, and can hide an item again.
        var all = (await admin.GetFromJsonAsync<Envelope<List<AdminAnnouncementDto>>>(AdminUrl))!.Data!;
        Assert.Contains(all, x => x.Title == hidden && !x.IsActive);
        Assert.Contains(all, x => x.Title == expired);
        await SaveAsync(admin, new { kind = "announcement", title = news, body = "Line one", isActive = false }, saved.Id);
        feed = (await member.GetFromJsonAsync<Envelope<FeedDto>>(FeedUrl))!.Data!;
        Assert.DoesNotContain(feed.Announcements, p => p.Title == news);
    }

    [Fact]
    public async Task SentNotifications_AppearInTheFeed()
    {
        var (superAdmin, _) = await factory.CreateSuperAdminAsync();
        var title = Unique("Exam dates");
        var sent = await superAdmin.PostAsJsonAsync("/api/v1/admin/notifications", new { title, body = "Check the app for details." });
        Assert.Equal(HttpStatusCode.OK, sent.StatusCode);

        var member = await factory.CreateSignedInClientAsync();
        var feed = (await member.GetFromJsonAsync<Envelope<FeedDto>>(FeedUrl))!.Data!;
        var n = Assert.Single(feed.Notifications, x => x.Title == title);
        Assert.Equal("Check the app for details.", n.Body);
    }

    [Fact]
    public async Task Input_IsValidated()
    {
        var (admin, _) = await factory.CreateAdminClientAsync();
        var response = await admin.PostAsJsonAsync(AdminUrl, new
        {
            kind = "opportunity", category = "lottery", title = "", body = new string('x', 2001),
            linkUrl = "javascript:alert(1)", publishDate = Today, expiryDate = Today.AddDays(-1),
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var fields = (await response.Content.ReadFromJsonAsync<Envelope<object>>())!.Errors.Select(e => e.Field).ToList();
        Assert.Equal(["category", "title", "body", "linkUrl", "expiryDate"], fields);

        var badKind = await admin.PostAsJsonAsync(AdminUrl, new { kind = "advert", title = "t", body = "b" });
        Assert.Equal(HttpStatusCode.BadRequest, badKind.StatusCode);

        var missing = await admin.PutAsJsonAsync($"{AdminUrl}/999999", new { kind = "announcement", title = "t", body = "b" });
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task OnlyAdmins_Manage_AndOnlySignedInAccounts_ReadTheFeed()
    {
        var member = await factory.CreateSignedInClientAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await member.GetAsync(AdminUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,
            (await member.PostAsJsonAsync(AdminUrl, new { kind = "announcement", title = "t", body = "b" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().GetAsync(FeedUrl)).StatusCode);
    }
}
