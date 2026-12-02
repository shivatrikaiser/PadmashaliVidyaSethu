using PadmashaliVidyaSetu.Api.Entities.Common;
using PadmashaliVidyaSetu.Api.Entities.Members;

namespace PadmashaliVidyaSetu.Api.Entities.Events;

/// <summary>
/// The IQ Explore user a member plays quizzes as: one per member (PVS registration ID) and one per mobile number, so
/// every member's quiz activity is their own even when family members share one PVS account. Made the first time the
/// member starts a quiz: IQ Explore finds its user with that mobile number (or creates one) and records the member's
/// PVS registration ID on it.
/// </summary>
public class IqExploreLink : AuditableEntity
{
    /// <summary>Primary key: the member (PVS-TT-NNNN).</summary>
    public string RegistrationId { get; set; } = string.Empty;
    public Member Member { get; set; } = null!;

    /// <summary>The mobile number (E.164) the IQ Explore user has. Unique: one member per mobile number.</summary>
    public string MobileNumber { get; set; } = string.Empty;

    /// <summary>IQ Explore's UserID and UserCode.</summary>
    public int IqExploreUserId { get; set; }
    public string? IqExploreUserCode { get; set; }

    /// <summary>True when IQ Explore created a new user for the member; false when it linked an existing user.</summary>
    public bool CreatedInIqExplore { get; set; }

    public DateTime LinkedDate { get; set; }
}
