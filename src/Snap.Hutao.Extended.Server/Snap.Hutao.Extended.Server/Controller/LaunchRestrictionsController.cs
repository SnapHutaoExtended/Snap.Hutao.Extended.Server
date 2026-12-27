// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[Route("Features/LaunchRestrictions")]
public sealed class LaunchRestrictionsController(IConfiguration configuration) : ControllerBase
{
    [HttpGet]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [SwaggerOperation(Summary = "查询普通启动限制", Description = "只读停用声明，默认全局停用。指定版本可附加独立停用标记。此接口不提供启用指令或下载地址。")]
    public IActionResult Get([FromQuery] string? version)
    {
        string? blocked = configuration["LaunchRestrictions:BlockedVersions"];
        bool explicitBlock = Version.TryParse(version, out Version? parsed) && parsed.Build >= 0
            && (blocked ?? "2.1.10").Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                .Contains(parsed.ToString(3), StringComparer.Ordinal);
        return Ok(new { disabled = true, scope = explicitBlock ? "version" : "global" });
    }
}
