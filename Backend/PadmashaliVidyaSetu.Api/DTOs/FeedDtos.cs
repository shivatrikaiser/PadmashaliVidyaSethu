namespace PadmashaliVidyaSetu.Api.DTOs;

// ---- Member app: home screen feed ----

/// <summary>
/// Everything the app's home screen lists: recent push notifications, and the announcements and opportunities
/// showing today. Each list is newest first.
/// </summary>
public sealed record FeedDto(
    IReadOnlyList<FeedNotificationDto> Notifications,
    IReadOnlyList<FeedPostDto> Announcements,
    IReadOnlyList<FeedPostDto> Opportunities);

/// <summary>A push notification sent from the admin portal (also shown in the app, for members who missed it).</summary>
public sealed record FeedNotificationDto(int Id, string Title, string Body, DateTime SentDate);

/// <summary>An announcement or opportunity. <c>Category</c>: opportunities only (scholarship, training, job, other).</summary>
public sealed record FeedPostDto(
    int Id,
    string? Category,
    string Title,
    string Body,
    string? LinkUrl,
    DateOnly PublishDate,
    DateOnly? ExpiryDate);

// ---- Admin portal ----

public sealed record AdminAnnouncementDto(
    int Id,
    string Kind,
    string? Category,
    string Title,
    string Body,
    string? LinkUrl,
    DateOnly PublishDate,
    DateOnly? ExpiryDate,
    bool IsActive,
    DateTime LastChangedDate,
    string? LastChangedBy);

/// <summary>
/// <c>Kind</c>: announcement | opportunity. <c>Category</c> (opportunities): scholarship | training | job | other.
/// <c>PublishDate</c> empty = today. <c>IsActive</c> false hides it from the app.
/// </summary>
public sealed record SaveAnnouncementRequest(
    string? Kind,
    string? Category,
    string? Title,
    string? Body,
    string? LinkUrl,
    DateOnly? PublishDate,
    DateOnly? ExpiryDate,
    bool IsActive = true);
