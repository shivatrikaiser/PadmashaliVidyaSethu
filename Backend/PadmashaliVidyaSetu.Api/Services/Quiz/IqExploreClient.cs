using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.Options;
using PadmashaliVidyaSetu.Api.Configuration;

namespace PadmashaliVidyaSetu.Api.Services.Quiz;

/// <summary>
/// IQ Explore's partner API for PVS (server to server, X-Api-Key). The contract is in Docs/IqExplore_PVS_Quiz.md:
/// IQ Explore keeps the users, contests, questions, timers and scores ("PVS Quiz" activity); PVS only links its
/// members to IQ Explore users and opens the quiz for them.
/// </summary>
public interface IIqExploreClient
{
    bool IsConfigured { get; }

    /// <summary>Finds the IQ Explore user for this PVS registration ID or mobile number, or creates one.</summary>
    Task<IqExploreUser> UpsertUserAsync(IqExploreUserRequest request, CancellationToken ct);

    /// <summary>The contest, or null when IQ Explore has no contest with this code.</summary>
    Task<IqExploreContest?> GetContestAsync(string contestCode, CancellationToken ct);

    /// <summary>A single-use link (valid a few minutes) that signs the member in and opens the contest.</summary>
    Task<IqExploreSession> StartSessionAsync(string contestCode, IqExploreSessionRequest request, CancellationToken ct);

    /// <summary>Scores of PVS members in the contest (available once the contest has ended).</summary>
    Task<IqExploreResults> GetResultsAsync(string contestCode, CancellationToken ct);
}

public sealed record IqExploreUserRequest(
    string PvsReferenceId,
    string FullName,
    string MobileNumber,
    string? Email,
    DateOnly DateOfBirth,
    string Gender,
    bool IsMinor,
    string? GuardianMobileNumber,
    string? Temple);

/// <summary><c>MobileNumber</c>: the number the IQ Explore user has (the one sent, unless the PVS ID was linked before).</summary>
public sealed record IqExploreUser(int UserId, string? UserCode, string? MobileNumber, bool Created, bool LinkedExisting);

public sealed record IqExploreContest(string ContestCode, string Title, DateTimeOffset StartsAt, DateTimeOffset EndsAt, string Status);

public sealed record IqExploreSessionRequest(string PvsReferenceId, string EventRegistrationNumber, string GroupName);

public sealed record IqExploreSession(string PlayUrl, DateTimeOffset ExpiresAt);

public sealed record IqExploreResults(string ContestCode, string Status, IReadOnlyList<IqExploreResult> Results);

public sealed record IqExploreResult(
    string PvsReferenceId,
    decimal Score,
    decimal MaxScore,
    int CorrectAnswers,
    int TotalQuestions,
    int TimeTakenSeconds,
    DateTimeOffset? SubmittedAt,
    int? Rank);

/// <summary>An error IQ Explore answered with: <see cref="Code"/> as in the contract (e.g. CONTEST_NOT_STARTED).</summary>
public sealed class IqExploreException(HttpStatusCode status, string code, string message) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
    public string Code { get; } = code;
}

/// <summary>IQ Explore could not be reached, or answered with something that is not the contract.</summary>
public sealed class IqExploreUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public static class IqExploreErrorCodes
{
    public const string MobileLinkedToAnotherPvsId = "MOBILE_LINKED_TO_ANOTHER_PVS_ID";
    public const string MobileNotAllowed = "MOBILE_NOT_ALLOWED";
    public const string PvsIdChanged = "PVS_ID_CHANGED";
    public const string ContestNotFound = "CONTEST_NOT_FOUND";
    public const string ContestNotStarted = "CONTEST_NOT_STARTED";
    public const string ContestEnded = "CONTEST_ENDED";
    public const string AlreadySubmitted = "ALREADY_SUBMITTED";
    public const string ContestFull = "CONTEST_FULL";
    public const string UserNotFound = "USER_NOT_FOUND";
    public const string ResultsNotReady = "RESULTS_NOT_READY";
}

public sealed class IqExploreClient(HttpClient http, IOptions<IqExploreOptions> options, ILogger<IqExploreClient> logger)
    : IIqExploreClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public bool IsConfigured => options.Value.IsConfigured;

    public async Task<IqExploreUser> UpsertUserAsync(IqExploreUserRequest request, CancellationToken ct) =>
        await SendAsync<IqExploreUser>(HttpMethod.Put, $"users/{Uri.EscapeDataString(request.PvsReferenceId)}", new
        {
            request.FullName,
            request.MobileNumber,
            request.Email,
            DateOfBirth = request.DateOfBirth.ToString("yyyy-MM-dd"),
            request.Gender,
            request.IsMinor,
            request.GuardianMobileNumber,
            request.Temple,
        }, ct);

    public async Task<IqExploreContest?> GetContestAsync(string contestCode, CancellationToken ct)
    {
        try
        {
            return await SendAsync<IqExploreContest>(HttpMethod.Get, $"contests/{Uri.EscapeDataString(contestCode)}", null, ct);
        }
        catch (IqExploreException e) when (e.Status == HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<IqExploreSession> StartSessionAsync(string contestCode, IqExploreSessionRequest request, CancellationToken ct) =>
        await SendAsync<IqExploreSession>(HttpMethod.Post, $"contests/{Uri.EscapeDataString(contestCode)}/sessions", request, ct);

    public async Task<IqExploreResults> GetResultsAsync(string contestCode, CancellationToken ct) =>
        await SendAsync<IqExploreResults>(HttpMethod.Get, $"contests/{Uri.EscapeDataString(contestCode)}/results", null, ct);

    private async Task<T> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken ct)
    {
        var o = options.Value;
        if (!o.IsConfigured) throw new IqExploreUnavailableException("IQ Explore is not configured.");

        using var message = new HttpRequestMessage(method, new Uri(new Uri(o.BaseUrl.TrimEnd('/') + "/"), "api/partner/v1/" + path));
        message.Headers.Add("X-Api-Key", o.ApiKey);
        if (body is not null) message.Content = JsonContent.Create(body, options: Json);

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, ct);
        }
        catch (Exception e) when (e is HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(e, "IQ Explore {Method} {Path} failed", method, path);
            throw new IqExploreUnavailableException("IQ Explore could not be reached.", e);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                try
                {
                    return await response.Content.ReadFromJsonAsync<T>(Json, ct)
                           ?? throw new IqExploreUnavailableException("IQ Explore sent an empty answer.");
                }
                catch (JsonException e)
                {
                    logger.LogWarning(e, "IQ Explore {Method} {Path}: unexpected answer", method, path);
                    throw new IqExploreUnavailableException("IQ Explore sent an unexpected answer.", e);
                }
            }

            IqExploreError? error = null;
            try { error = await response.Content.ReadFromJsonAsync<IqExploreError>(Json, ct); }
            catch (Exception e) when (e is JsonException or NotSupportedException or InvalidOperationException) { }

            logger.LogInformation("IQ Explore {Method} {Path}: {Status} {Code}", method, path, (int)response.StatusCode, error?.Code);
            if (error?.Code is { Length: > 0 } code)
                throw new IqExploreException(response.StatusCode, code, error.Message ?? code);
            if (response.StatusCode == HttpStatusCode.NotFound)
                throw new IqExploreException(response.StatusCode, IqExploreErrorCodes.ContestNotFound, "Not found.");
            throw new IqExploreUnavailableException($"IQ Explore answered {(int)response.StatusCode}.");
        }
    }

    private sealed record IqExploreError(string? Code, string? Message);
}
