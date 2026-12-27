// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Controller.Filter;
using Snap.Hutao.Extended.Server.Model.Entity.Announcement;
using Snap.Hutao.Extended.Server.Service.Announcement;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class AnnouncementController : ControllerBase
{
    private readonly AnnouncementService announcementService;

    public AnnouncementController(AnnouncementService announcementService)
    {
        this.announcementService = announcementService;
    }

    [HttpPost("List")]
    public async Task<IActionResult> List([FromBody] HashSet<long> excludedIds, [FromQuery] string? locale = null)
    {
        // Do not return any announcement for non hutao client requests
        if (!this.TryGetClientVersion(out Version? currentVersion))
        {
            return Model.Response.Response<List<EntityAnnouncement>>.Success("获取公告成功", []);
        }

        List<EntityAnnouncement> results = await announcementService
            .GetAnnouncementsAsync(currentVersion, AnnouncementService.LocaleOrDefault(locale), excludedIds ?? [])
            .ConfigureAwait(false);

        return Model.Response.Response<List<EntityAnnouncement>>.Success("获取公告成功", results);
    }
}