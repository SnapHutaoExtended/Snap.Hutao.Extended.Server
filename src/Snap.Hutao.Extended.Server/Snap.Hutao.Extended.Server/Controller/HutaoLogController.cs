// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.RateLimiting;
using Snap.Hutao.Extended.Server.Model.Upload;
using Snap.Hutao.Extended.Server.Service.Telemetry;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
public sealed class HutaoLogController(TelemetryService telemetryService) : ControllerBase
{
    [HttpPost("Summary")]
    [EnableRateLimiting(TelemetryService.RateLimit)]
    [RequestSizeLimit(256)]
    [SwaggerOperation(Summary = "累计自愿提交的崩溃摘要", Description = "仅接受明确同意、应用版本、Windows 大版本与错误类别。按 UTC 日聚合，保留 30 天。")]
    public async Task<IActionResult> SummaryAsync([FromBody] CrashSummaryUpload summary)
    {
        if (summary is null || !summary.IsValid())
        {
            return BadRequest();
        }

        return await telemetryService.CountAsync(summary).ConfigureAwait(false)
            ? NoContent()
            : StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    [Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
    [HttpGet("/api/web/maintenance/crash-summaries")]
    [SwaggerOperation(Summary = "查看当日崩溃摘要计数", Description = "仅维护者可查看 UTC 当日按应用版本、Windows 大版本和错误类别的计数。")]
    public async Task<IActionResult> CountsAsync()
    {
        return Ok(await telemetryService.TodayAsync().ConfigureAwait(false));
    }

    [HttpPost("Upload")]
    [HttpGet("ByDeviceId")]
    [SwaggerOperation(Summary = "已停用的旧日志接口", Description = "不再接收原始日志或按设备返回日志。")]
    public IActionResult Retired()
    {
        return StatusCode(StatusCodes.Status410Gone);
    }
}
