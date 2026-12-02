namespace PadmashaliVidyaSetu.Api.DTOs;

// ---- Member app ----

/// <summary>
/// An event as one member sees it: only the groups that fit the member's age (on <see cref="AgeAsOnDate"/>) and
/// gender, and the member's own registration, if any.
/// </summary>
public sealed record MemberEventDto(
    int EventId,
    string Code,
    string Title,
    string? Description,
    string? Venue,
    DateOnly EventDate,
    DateOnly AgeAsOnDate,
    DateOnly RegistrationOpensDate,
    DateOnly RegistrationClosesDate,
    int MaxGroupsPerMember,
    /// <summary>The member's age on <see cref="AgeAsOnDate"/>.</summary>
    int Age,
    /// <summary>Today is between the opening and closing dates: the member can register, change or cancel.</summary>
    bool IsRegistrationOpen,
    IReadOnlyList<MemberEventGroupDto> Groups,
    MemberEventRegistrationDto? Registration,
    /// <summary>Quiz events (powered by IQ Explore) only.</summary>
    MemberQuizDto? Quiz = null);

/// <summary><c>HasQuiz</c>: quiz events - the group has its IQ Explore contest, so its members can play.</summary>
public sealed record MemberEventGroupDto(int Id, string Name, int MinAge, int MaxAge, string? Gender, bool IsFull, bool HasQuiz = false);

/// <summary>
/// When registered members play the quiz: everyone at the same time on the event date, from <c>StartTime</c> until
/// <c>EndTime</c> (India time). <c>Status</c>: <see cref="QuizStatuses"/>. <c>PlaysAsMobile</c>: the (masked) mobile
/// number the member plays with in IQ Explore, once linked.
/// </summary>
public sealed record MemberQuizDto(TimeOnly StartTime, TimeOnly EndTime, string Status, string? PlaysAsMobile);

public static class QuizStatuses
{
    public const string Upcoming = "Upcoming";
    public const string Live = "Live";
    public const string Ended = "Ended";
}

/// <summary>
/// Starts the quiz for one of the member's registered groups (<c>GroupId</c> may be left out when only one has a quiz).
/// Each member plays with their own mobile number: when the number is already used by another member, the app asks for
/// the member's own number, verified with a code (<c>MobileVerificationId</c>, from POST members/mobile-verifications/verify).
/// </summary>
public sealed record StartQuizRequest(int? GroupId, string? MobileNumber = null, Guid? MobileVerificationId = null);

/// <summary>Open <c>PlayUrl</c> straight away: it signs the member in to the quiz once and expires at <c>ExpiresAt</c>.</summary>
public sealed record QuizSessionDto(string PlayUrl, DateTimeOffset ExpiresAt, string PlaysAsMobile);

/// <summary>The member's (active) registration for the event.</summary>
public sealed record MemberEventRegistrationDto(string RegistrationNumber, DateTime RegisteredDate, IReadOnlyList<int> GroupIds,
    IReadOnlyList<string> GroupNames);

public sealed record EventRegistrationRequest(IReadOnlyList<int>? GroupIds);

/// <summary>Shown on the "Registered" screen.</summary>
public sealed record EventRegistrationResultDto(
    string RegistrationNumber,
    int EventId,
    string EventTitle,
    DateOnly EventDate,
    string? Venue,
    string RegistrationId,
    string MemberName,
    IReadOnlyList<string> Groups);

// ---- Admin portal ----

public sealed record AdminEventRowDto(
    int Id,
    string Code,
    string Title,
    DateOnly EventDate,
    DateOnly RegistrationOpensDate,
    DateOnly RegistrationClosesDate,
    bool IsPublished,
    bool IsActive,
    int GroupCount,
    int RegistrationCount,
    bool IsQuiz = false);

public sealed record AdminEventDto(
    int Id,
    string Code,
    string Title,
    string? Description,
    string? Venue,
    DateOnly EventDate,
    DateOnly AgeAsOnDate,
    DateOnly RegistrationOpensDate,
    DateOnly RegistrationClosesDate,
    int MaxGroupsPerMember,
    bool IsPublished,
    bool IsActive,
    int RegistrationCount,
    IReadOnlyList<AdminEventGroupDto> Groups,
    DateTime? ModifiedDate,
    string? ModifiedBy,
    bool IsQuiz = false,
    TimeOnly? QuizStartTime = null,
    TimeOnly? QuizEndTime = null);

public sealed record AdminEventGroupDto(int Id, string Name, int MinAge, int MaxAge, int? GenderId, string? GenderName,
    int? Capacity, int RegistrationCount, string? QuizContestCode = null);

/// <summary>Adds or updates an event with its groups (the list replaces the event's groups, in this order).</summary>
public sealed record SaveEventRequest(
    string? Code,
    string? Title,
    string? Description,
    string? Venue,
    DateOnly? EventDate,
    DateOnly? AgeAsOnDate,
    DateOnly? RegistrationOpensDate,
    DateOnly? RegistrationClosesDate,
    int MaxGroupsPerMember,
    bool IsPublished,
    bool IsActive,
    IReadOnlyList<SaveEventGroupRequest>? Groups,
    bool IsQuiz = false,
    TimeOnly? QuizStartTime = null,
    TimeOnly? QuizEndTime = null);

/// <summary><c>Id</c> null = a new group. <c>QuizContestCode</c>: quiz events - the group's IQ Explore contest.</summary>
public sealed record SaveEventGroupRequest(int? Id, string? Name, int? MinAge, int? MaxAge, int? GenderId, int? Capacity,
    string? QuizContestCode = null);

public sealed record AdminEventRegistrationDto(
    string RegistrationNumber,
    string RegistrationId,
    string FullName,
    string Gender,
    int Age,
    IReadOnlyList<string> Groups,
    string Temple,
    string Mobile,
    bool IsActive,
    DateTime RegisteredDate,
    DateTime? CancelledDate);

/// <summary>Quiz scores from IQ Explore, per group (contest), with the PVS members they belong to.</summary>
public sealed record AdminQuizContestResultsDto(
    string Group,
    string ContestCode,
    /// <summary>IQ Explore's contest status, or null when the results could not be read (see <c>Message</c>).</summary>
    string? Status,
    string? Message,
    IReadOnlyList<AdminQuizResultDto> Results);

public sealed record AdminQuizResultDto(
    int? Rank,
    string? RegistrationNumber,
    string RegistrationId,
    string FullName,
    decimal Score,
    decimal MaxScore,
    int CorrectAnswers,
    int TotalQuestions,
    int TimeTakenSeconds,
    DateTimeOffset? SubmittedAt);
