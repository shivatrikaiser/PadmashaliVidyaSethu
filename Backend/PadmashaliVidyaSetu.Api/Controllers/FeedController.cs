using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PadmashaliVidyaSetu.Api.Authorization;
using PadmashaliVidyaSetu.Api.Common;
using PadmashaliVidyaSetu.Api.DTOs;
using PadmashaliVidyaSetu.Api.Services.Feed;

namespace PadmashaliVidyaSetu.Api.Controllers;

/// <summary>The app's home screen lists: notifications, announcements and opportunities. Any signed-in account.</summary>
[ApiController]
[Authorize(Policy = Policies.Member)]
[Route("api/v1/feed")]
public sealed class FeedController(IFeedService feed) : ControllerBase
{
    [HttpGet]
    public async Task<ActionResult<ApiResponse<FeedDto>>> Get(CancellationToken ct) =>
        Ok(ApiResponse<FeedDto>.Ok(await feed.GetAsync(ct)));
}

/// <summary>Announcements and opportunities shown on the app's home screen.</summary>
[ApiController]
[Authorize(Policy = Policies.Admin)]
[Route("api/v1/admin/announcements")]
public sealed class AdminAnnouncementsController(IAdminAnnouncementService announcements) : ControllerBase
{
    /// <summary>All of them (hidden and expired too), newest first.</summary>
    [HttpGet]
    public async Task<ActionResult<ApiResponse<IReadOnlyList<AdminAnnouncementDto>>>> List(CancellationToken ct) =>
        Ok(ApiResponse<IReadOnlyList<AdminAnnouncementDto>>.Ok(await announcements.ListAsync(ct)));

    [HttpPost]
    public async Task<ActionResult<ApiResponse<AdminAnnouncementDto>>> Add(SaveAnnouncementRequest request, CancellationToken ct) =>
        Ok(ApiResponse<AdminAnnouncementDto>.Ok(await announcements.SaveAsync(null, request, ct), "Saved."));

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ApiResponse<AdminAnnouncementDto>>> Update(int id, SaveAnnouncementRequest request, CancellationToken ct) =>
        Ok(ApiResponse<AdminAnnouncementDto>.Ok(await announcements.SaveAsync(id, request, ct), "Saved."));
}
