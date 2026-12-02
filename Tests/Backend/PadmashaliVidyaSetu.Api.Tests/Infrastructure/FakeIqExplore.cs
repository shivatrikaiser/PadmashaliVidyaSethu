using System.Collections.Concurrent;
using System.Net;
using PadmashaliVidyaSetu.Api.Services.Quiz;

namespace PadmashaliVidyaSetu.Api.Tests.Infrastructure;

/// <summary>
/// IQ Explore's partner API as the contract describes it (Docs/IqExplore_PVS_Quiz.md), in memory: one user per PVS ID
/// and per mobile number, contests by code, one play per user and contest.
/// </summary>
public sealed class FakeIqExplore : IIqExploreClient
{
    private readonly object _gate = new();
    private int _nextUserId = 1000;

    public bool IsConfigured => true;

    /// <summary>IQ Explore users: mobile → (user id, PVS ID or null for a user who signed up in IQ Explore).</summary>
    public ConcurrentDictionary<string, (int UserId, string? PvsReferenceId)> UsersByMobile { get; } = new();
    public ConcurrentQueue<IqExploreUserRequest> UserRequests { get; } = new();
    public ConcurrentDictionary<string, IqExploreContest> Contests { get; } = new(StringComparer.OrdinalIgnoreCase);
    public ConcurrentQueue<(string ContestCode, IqExploreSessionRequest Request)> Sessions { get; } = new();
    public ConcurrentDictionary<(string ContestCode, string PvsReferenceId), IqExploreResult> Results { get; } = new();

    public Task<IqExploreUser> UpsertUserAsync(IqExploreUserRequest request, CancellationToken ct)
    {
        UserRequests.Enqueue(request);
        lock (_gate)
        {
            var mine = UsersByMobile.FirstOrDefault(u => u.Value.PvsReferenceId == request.PvsReferenceId);
            if (mine.Key is not null)
                return Task.FromResult(new IqExploreUser(mine.Value.UserId, "U" + mine.Value.UserId, mine.Key, false, true));

            if (UsersByMobile.TryGetValue(request.MobileNumber, out var existing))
            {
                if (existing.PvsReferenceId is not null)
                    throw new IqExploreException(HttpStatusCode.Conflict, IqExploreErrorCodes.MobileLinkedToAnotherPvsId, "Linked to another PVS ID.");
                UsersByMobile[request.MobileNumber] = (existing.UserId, request.PvsReferenceId);
                return Task.FromResult(new IqExploreUser(existing.UserId, "U" + existing.UserId, request.MobileNumber, false, true));
            }

            var id = ++_nextUserId;
            UsersByMobile[request.MobileNumber] = (id, request.PvsReferenceId);
            return Task.FromResult(new IqExploreUser(id, "U" + id, request.MobileNumber, true, false));
        }
    }

    public Task<IqExploreContest?> GetContestAsync(string contestCode, CancellationToken ct) =>
        Task.FromResult(Contests.GetValueOrDefault(contestCode));

    public Task<IqExploreSession> StartSessionAsync(string contestCode, IqExploreSessionRequest request, CancellationToken ct)
    {
        if (!Contests.ContainsKey(contestCode))
            throw new IqExploreException(HttpStatusCode.NotFound, IqExploreErrorCodes.ContestNotFound, "No such contest.");
        if (Results.ContainsKey((contestCode, request.PvsReferenceId)))
            throw new IqExploreException(HttpStatusCode.Conflict, IqExploreErrorCodes.AlreadySubmitted, "Already played.");
        Sessions.Enqueue((contestCode, request));
        return Task.FromResult(new IqExploreSession($"https://quiz.iqexplore.test/play/pvs?token={Guid.NewGuid():N}",
            DateTimeOffset.UtcNow.AddMinutes(2)));
    }

    public Task<IqExploreResults> GetResultsAsync(string contestCode, CancellationToken ct)
    {
        if (!Contests.TryGetValue(contestCode, out var contest))
            throw new IqExploreException(HttpStatusCode.NotFound, IqExploreErrorCodes.ContestNotFound, "No such contest.");
        var rows = Results.Where(r => string.Equals(r.Key.ContestCode, contestCode, StringComparison.OrdinalIgnoreCase))
            .Select(r => r.Value).ToList();
        return Task.FromResult(new IqExploreResults(contest.ContestCode, "Ended", rows));
    }
}
