// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Extended.Server.Controller.Filter;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Announcement;
using Snap.Hutao.Extended.Server.Model.WebPortal;
using Snap.Hutao.Extended.Server.Service.Announcement;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/announcements")]
[RequestSizeLimit(65536)]
public sealed class WebAnnouncementAdminController(AppDbContext database) : ControllerBase
{
    private const int PageSize = 20;

    [HttpGet]
    [SwaggerOperation(Summary = "列出客户端公告", Description = "需要维护者网页会话。每页 20 条，含已撤回、已过期的公告。")]
    public async Task<IActionResult> ListAsync(CancellationToken token, [FromQuery] int page = 1)
    {
        if (page is < 1 or > 1000000)
        {
            return BadRequest();
        }

        List<EntityAnnouncement> rows = await database.Announcements.AsNoTracking()
            .OrderByDescending(item => item.LastUpdateTime).ThenByDescending(item => item.Id).ThenBy(item => item.Locale)
            .Skip((page - 1) * PageSize).Take(PageSize + 1).ToListAsync(token).ConfigureAwait(false);
        return Ok(new { items = rows.Take(PageSize).Select(View), hasNext = rows.Count > PageSize });
    }

    [HttpPost("preview")]
    [SwaggerOperation(Summary = "预览客户端公告", Description = "校验公告并返回和发布时相同的纯文本内容，不写入数据库。")]
    public IActionResult Preview([FromBody] AnnouncementDraft draft)
    {
        return draft.TryPrepare(out EntityAnnouncement? row) ? Ok(View(row)) : BadRequest(new { error = "announcementInvalid" });
    }

    [HttpPost]
    [SwaggerOperation(Summary = "发布客户端公告", Description = "按客户端语言和最高版本筛选。公告自发布之日起显示 30 天。")]
    public async Task<IActionResult> PublishAsync([FromBody] AnnouncementDraft draft, CancellationToken token)
    {
        if (!draft.TryPrepare(out EntityAnnouncement? item))
        {
            return BadRequest(new { error = "announcementInvalid" });
        }

        database.Announcements.Add(item);
        await database.SaveChangesAsync(token).ConfigureAwait(false);
        return Ok(View(item));
    }

    [HttpPut("{id:long}/{locale}")]
    [SwaggerOperation(Summary = "更新或重新发布客户端公告", Description = "必须提供当前修订号，不允许修改语言。更新后重新计算 30 天有效期。")]
    public async Task<IActionResult> UpdateAsync(long id, string locale, [FromQuery] long revision, [FromBody] AnnouncementDraft draft, CancellationToken token)
    {
        if (!draft.TryPrepare(out EntityAnnouncement? item) || item.Locale != locale || revision is <= 0 or long.MaxValue)
        {
            return BadRequest(new { error = "announcementInvalid" });
        }

        item.Id = id;
        item.LastUpdateTime = Math.Max(item.LastUpdateTime, revision + 1);
        int changed = await Match(id, locale, revision).ExecuteUpdateAsync(update => update
            .SetProperty(row => row.Title, item.Title)
            .SetProperty(row => row.Content, item.Content)
            .SetProperty(row => row.Severity, item.Severity)
            .SetProperty(row => row.Link, item.Link)
            .SetProperty(row => row.MaxPresentVersion, item.MaxPresentVersion)
            .SetProperty(row => row.WithdrawnAt, (long?)null)
            .SetProperty(row => row.LastUpdateTime, item.LastUpdateTime), token).ConfigureAwait(false);
        return changed == 1 ? Ok(View(item)) : Conflict(new { error = "announcementConflict" });
    }

    [HttpPost("{id:long}/{locale}/withdraw")]
    [SwaggerOperation(Summary = "撤回客户端公告", Description = "提交当前修订号。保留原始内容，客户端下次刷新将不再显示此公告。")]
    public async Task<IActionResult> WithdrawAsync(long id, string locale, [FromQuery] long revision, CancellationToken token)
    {
        if (revision is <= 0 or long.MaxValue)
        {
            return BadRequest(new { error = "announcementInvalid" });
        }

        long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        long next = Math.Max(now, revision + 1);
        int changed = await Match(id, locale, revision).Where(row => row.WithdrawnAt == null)
            .ExecuteUpdateAsync(update => update
                .SetProperty(row => row.WithdrawnAt, now)
                .SetProperty(row => row.LastUpdateTime, next), token).ConfigureAwait(false);
        return changed == 1 ? NoContent() : Conflict(new { error = "announcementConflict" });
    }

    private static object View(EntityAnnouncement row)
    {
        return new
        {
            id = row.Id,
            locale = row.Locale,
            revision = row.LastUpdateTime,
            title = row.Title,
            content = row.Content,
            severity = (int)row.Severity,
            link = row.Link,
            maxPresentVersion = row.MaxPresentVersion ?? string.Empty,
            withdrawn = row.WithdrawnAt.HasValue,
            expired = row.LastUpdateTime < (DateTimeOffset.UtcNow - AnnouncementService.MinAnnouncementTimeThreshold).ToUnixTimeSeconds(),
        };
    }

    private IQueryable<EntityAnnouncement> Match(long id, string locale, long revision)
    {
        return database.Announcements.Where(item => item.Id == id && item.Locale == locale && item.LastUpdateTime == revision);
    }
}
