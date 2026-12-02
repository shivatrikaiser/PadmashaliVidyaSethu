using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using PadmashaliVidyaSetu.Api.Entities.Settings;
using PadmashaliVidyaSetu.Api.Services.Admin;

namespace PadmashaliVidyaSetu.Api.Data.Configurations;

public class AppBrandingConfiguration : IEntityTypeConfiguration<AppBranding>
{
    public void Configure(EntityTypeBuilder<AppBranding> b)
    {
        b.ToTable("AppBranding", t => t.HasCheckConstraint("CK_AppBranding_Singleton", "[AppBrandingId] = 1"));
        b.HasKey(e => e.AppBrandingId);
        b.Property(e => e.AppBrandingId).ValueGeneratedNever();
        b.Property(e => e.SponsorName).HasMaxLength(150);
        b.Property(e => e.SponsorOrganisation).HasMaxLength(150);
        b.Property(e => e.SponsorAddress).HasMaxLength(300);
        b.Property(e => e.PoweredBy).HasMaxLength(150);
        b.Property(e => e.PoweredByUrl).HasMaxLength(500);
        b.Property(e => e.SponsorLogoContentType).HasMaxLength(30).IsUnicode(false);
        b.Property(e => e.ModifiedDate).HasColumnType("datetime2(3)");
        b.Property(e => e.ModifiedBy).HasMaxLength(ConfigurationExtensions.AuditUserLength);
        b.HasData(new AppBranding
        {
            AppBrandingId = AppBranding.SingletonId, PoweredBy = "IQ Explore", PoweredByUrl = AppBranding.DefaultPoweredByUrl,
        });
    }
}

public class FooterSponsorConfiguration : IEntityTypeConfiguration<FooterSponsor>
{
    public void Configure(EntityTypeBuilder<FooterSponsor> b)
    {
        b.ToTable("FooterSponsors");
        b.HasKey(e => e.FooterSponsorId);
        b.Property(e => e.Name).HasMaxLength(BrandingService.MaxTextLength).IsRequired();
        b.Property(e => e.Designation).HasMaxLength(BrandingService.MaxTextLength);
        b.Property(e => e.CompanyName).HasMaxLength(BrandingService.MaxTextLength);
        b.ConfigureAudit();
        b.HasIndex(e => new { e.IsActive, e.DisplayOrder });
    }
}

public class AppVersionConfiguration : IEntityTypeConfiguration<AppVersion>
{
    public void Configure(EntityTypeBuilder<AppVersion> b)
    {
        b.ToTable("AppVersions", t =>
        {
            t.HasCheckConstraint("CK_AppVersions_Platform", "[Platform] IN ('android', 'ios')");
            // major.minor.patch, digits only (compared numerically by the app).
            t.HasCheckConstraint("CK_AppVersions_LatestVersion",
                "[LatestVersion] LIKE '[0-9]%.[0-9]%.[0-9]%' AND [LatestVersion] NOT LIKE '%[^0-9.]%'");
        });
        b.HasKey(e => e.Platform);
        b.Property(e => e.Platform).HasMaxLength(20).IsUnicode(false);
        b.Property(e => e.LatestVersion).HasMaxLength(20).IsUnicode(false);
        b.Property(e => e.StoreUrl).HasMaxLength(500);
        b.Property(e => e.ModifiedDate).HasColumnType("datetime2(3)");
        b.Property(e => e.ModifiedBy).HasMaxLength(ConfigurationExtensions.AuditUserLength);
        b.HasData(
            new AppVersion
            {
                Platform = AppVersion.Android, LatestVersion = "1.0.0", IsMandatory = true,
                StoreUrl = "https://play.google.com/store/apps/details?id=com.vidyasethu.pvs",
            },
            new AppVersion { Platform = AppVersion.Ios, LatestVersion = "1.0.0", IsMandatory = true });
    }
}

public class AnnouncementConfiguration : IEntityTypeConfiguration<Announcement>
{
    public void Configure(EntityTypeBuilder<Announcement> b)
    {
        b.ToTable("Announcements", t =>
        {
            t.HasCheckConstraint("CK_Announcements_Kind",
                "([Kind] = 'announcement' AND [Category] IS NULL) "
                + "OR ([Kind] = 'opportunity' AND [Category] IN ('scholarship', 'training', 'job', 'other'))");
            t.HasCheckConstraint("CK_Announcements_Dates", "[ExpiryDate] IS NULL OR [ExpiryDate] >= [PublishDate]");
        });
        b.HasKey(e => e.AnnouncementId);
        b.Property(e => e.Kind).HasMaxLength(20).IsUnicode(false).IsRequired();
        b.Property(e => e.Category).HasMaxLength(20).IsUnicode(false);
        b.Property(e => e.Title).HasMaxLength(Announcement.MaxTitleLength).IsRequired();
        b.Property(e => e.Body).HasMaxLength(Announcement.MaxBodyLength).IsRequired();
        b.Property(e => e.LinkUrl).HasMaxLength(Announcement.MaxLinkLength);
        b.ConfigureAudit();
        // The app's query: active posts of a kind, newest first.
        b.HasIndex(e => new { e.Kind, e.IsActive, e.PublishDate });
    }
}

public class PushNotificationConfiguration : IEntityTypeConfiguration<PushNotification>
{
    public void Configure(EntityTypeBuilder<PushNotification> b)
    {
        b.ToTable("PushNotifications");
        b.HasKey(e => e.PushNotificationId);
        b.Property(e => e.Title).HasMaxLength(PushNotification.MaxTitleLength).IsRequired();
        b.Property(e => e.Body).HasMaxLength(PushNotification.MaxBodyLength).IsRequired();
        b.Property(e => e.Topic).HasMaxLength(100).IsUnicode(false).IsRequired();
        b.Property(e => e.FcmMessageId).HasMaxLength(200).IsUnicode(false);
        b.Property(e => e.SentDate).HasColumnType("datetime2(3)");
        b.Property(e => e.SentBy).HasMaxLength(ConfigurationExtensions.AuditUserLength);
        b.HasIndex(e => e.SentDate);
    }
}
