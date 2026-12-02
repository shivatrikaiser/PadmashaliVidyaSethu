using PadmashaliVidyaSetu.Api.Entities.Common;

namespace PadmashaliVidyaSetu.Api.Entities.Settings;

/// <summary>
/// A post on the app's home screen, written in the admin portal: an <b>announcement</b> (news from the Sangha) or an
/// <b>opportunity</b> (scholarship, training, job, ...). Members see it from <see cref="PublishDate"/> until
/// <see cref="ExpiryDate"/> (India dates, inclusive). <see cref="AuditableEntity.IsActive"/> false = hidden by an admin.
/// </summary>
public class Announcement : AuditableEntity
{
    public const int MaxTitleLength = 150;
    public const int MaxBodyLength = 2000;
    public const int MaxLinkLength = 500;

    public const string KindAnnouncement = "announcement";
    public const string KindOpportunity = "opportunity";
    public static readonly string[] Kinds = [KindAnnouncement, KindOpportunity];

    /// <summary>Opportunities only.</summary>
    public static readonly string[] Categories = ["scholarship", "training", "job", "other"];

    public int AnnouncementId { get; set; }

    /// <summary><see cref="KindAnnouncement"/> or <see cref="KindOpportunity"/>.</summary>
    public string Kind { get; set; } = KindAnnouncement;

    /// <summary>One of <see cref="Categories"/> for an opportunity; null for an announcement.</summary>
    public string? Category { get; set; }

    public string Title { get; set; } = string.Empty;

    /// <summary>Plain text; line breaks kept.</summary>
    public string Body { get; set; } = string.Empty;

    /// <summary>Optional https link for details or applying ("Open link" in the app).</summary>
    public string? LinkUrl { get; set; }

    /// <summary>First day members see it.</summary>
    public DateOnly PublishDate { get; set; }

    /// <summary>Last day members see it; null = until hidden.</summary>
    public DateOnly? ExpiryDate { get; set; }
}
