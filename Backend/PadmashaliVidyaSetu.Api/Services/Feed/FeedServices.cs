using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using PadmashaliVidyaSetu.Api.Common;
using PadmashaliVidyaSetu.Api.Data;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Entities.Compliance;
using PadmashaliVidyaSetu.Api.Entities.Settings;
using PadmashaliVidyaSetu.Api.Logging;
using PadmashaliVidyaSetu.Api.Services.Notifications;

namespace PadmashaliVidyaSetu.Api.Services.Feed;

public interface IFeedService
{
    Task<FeedDto> GetAsync(CancellationToken ct);
}

/// <summary>The app's home screen lists: recent push notifications, and the announcements / opportunities showing today.</summary>
public sealed class FeedService(AppDbContext db, IOptions<FirebaseOptions> firebase, TimeProvider clock) : IFeedService
{
    /// <summary>Notifications older than this drop off the home screen.</summary>
    public static readonly TimeSpan NotificationWindow = TimeSpan.FromDays(30);
    public const int MaxNotifications = 20;
    public const int MaxPosts = 50;

    public async Task<FeedDto> GetAsync(CancellationToken ct)
    {
        var since = clock.GetUtcNow().UtcDateTime - NotificationWindow;
        var topic = firebase.Value.AllUsersTopic;
        var notifications = await db.PushNotifications.AsNoTracking()
            .Where(n => n.Topic == topic && n.SentDate >= since)
            .OrderByDescending(n => n.SentDate)
            .Take(MaxNotifications)
            .Select(n => new FeedNotificationDto(n.PushNotificationId, n.Title, n.Body, n.SentDate))
            .ToListAsync(ct);

        var today = clock.TodayInIndia();
        var posts = await db.Announcements.AsNoTracking()
            .Where(a => a.IsActive && a.PublishDate <= today && (a.ExpiryDate == null || a.ExpiryDate >= today))
            .OrderByDescending(a => a.PublishDate).ThenByDescending(a => a.AnnouncementId)
            .Select(a => new { a.Kind, Post = new FeedPostDto(a.AnnouncementId, a.Category, a.Title, a.Body, a.LinkUrl, a.PublishDate, a.ExpiryDate) })
            .ToListAsync(ct);

        return new FeedDto(
            notifications,
            posts.Where(p => p.Kind == Announcement.KindAnnouncement).Select(p => p.Post).Take(MaxPosts).ToList(),
            posts.Where(p => p.Kind == Announcement.KindOpportunity).Select(p => p.Post).Take(MaxPosts).ToList());
    }
}

public interface IAdminAnnouncementService
{
    Task<IReadOnlyList<AdminAnnouncementDto>> ListAsync(CancellationToken ct);
    Task<AdminAnnouncementDto> SaveAsync(int? id, SaveAnnouncementRequest request, CancellationToken ct);
}

/// <summary>Announcements and opportunities for the app's home screen (admin portal).</summary>
public sealed class AdminAnnouncementService(AppDbContext db, IAuditLogger audit, TimeProvider clock) : IAdminAnnouncementService
{
    public async Task<IReadOnlyList<AdminAnnouncementDto>> ListAsync(CancellationToken ct) =>
        await db.Announcements.AsNoTracking()
            .OrderByDescending(a => a.PublishDate).ThenByDescending(a => a.AnnouncementId)
            .Select(a => ToDto(a))
            .ToListAsync(ct);

    /// <summary>Adds (<paramref name="id"/> null) or updates an announcement / opportunity.</summary>
    public async Task<AdminAnnouncementDto> SaveAsync(int? id, SaveAnnouncementRequest request, CancellationToken ct)
    {
        var errors = new List<ApiError>();
        var kind = request.Kind.Tidy().ToLowerInvariant();
        if (!Announcement.Kinds.Contains(kind)) errors.Add(new("kind", "Choose Announcement or Opportunity."));

        var category = request.Category.Tidy().ToLowerInvariant();
        string? storedCategory = null;
        if (kind == Announcement.KindOpportunity)
        {
            if (!Announcement.Categories.Contains(category))
                errors.Add(new("category", "Choose Scholarship, Training, Job or Other."));
            else storedCategory = category;
        }

        var title = request.Title.Tidy();
        if (title.Length == 0) errors.Add(new("title", "Enter a title."));
        else if (title.Length > Announcement.MaxTitleLength)
            errors.Add(new("title", $"At most {Announcement.MaxTitleLength} characters."));

        var body = MultiLine(request.Body);
        if (body.Length == 0) errors.Add(new("body", "Enter the text."));
        else if (body.Length > Announcement.MaxBodyLength)
            errors.Add(new("body", $"At most {Announcement.MaxBodyLength} characters."));

        var link = request.LinkUrl?.Trim();
        if (string.IsNullOrEmpty(link)) link = null;
        else if (link.Length > Announcement.MaxLinkLength)
            errors.Add(new("linkUrl", $"At most {Announcement.MaxLinkLength} characters."));
        else if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
            errors.Add(new("linkUrl", "Enter a full web address starting with https://"));

        var publish = request.PublishDate ?? clock.TodayInIndia();
        if (request.ExpiryDate is { } expiry && expiry < publish)
            errors.Add(new("expiryDate", "Must be on or after the publish date."));
        if (errors.Count > 0) throw new RequestValidationException(errors);

        Announcement a;
        if (id is null)
        {
            a = new Announcement();
            db.Announcements.Add(a);
        }
        else
        {
            a = await db.Announcements.SingleOrDefaultAsync(x => x.AnnouncementId == id, ct)
                ?? throw new NotFoundException("This item no longer exists.");
        }

        a.Kind = kind;
        a.Category = storedCategory;
        a.Title = title;
        a.Body = body;
        a.LinkUrl = link;
        a.PublishDate = publish;
        a.ExpiryDate = request.ExpiryDate;
        a.IsActive = request.IsActive;

        audit.Add(AuditActions.AnnouncementSaved, "Announcement", id?.ToString(),
            $"{(id is null ? "added" : "updated")} {kind} '{title}' ({(a.IsActive ? "showing" : "hidden")})");
        await db.SaveChangesAsync(ct);
        return ToDto(a);
    }

    private static AdminAnnouncementDto ToDto(Announcement a) =>
        new(a.AnnouncementId, a.Kind, a.Category, a.Title, a.Body, a.LinkUrl, a.PublishDate, a.ExpiryDate, a.IsActive,
            a.ModifiedDate ?? a.CreatedDate, a.ModifiedBy ?? a.CreatedBy);

    /// <summary>Lines kept (each tidied); more than one blank line in a row becomes one.</summary>
    private static string MultiLine(string? value)
    {
        var lines = (value ?? string.Empty).Replace("\r\n", "\n").Split('\n').Select(l => l.Tidy()).ToList();
        return string.Join('\n', lines.Where((l, i) => l.Length > 0 || (i > 0 && lines[i - 1].Length > 0))).Trim();
    }
}
