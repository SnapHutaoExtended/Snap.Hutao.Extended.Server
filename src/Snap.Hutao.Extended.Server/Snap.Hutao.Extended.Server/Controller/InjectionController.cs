// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Injection;
using Snap.Hutao.Extended.Server.Model.Injection;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service.Injection;
using Swashbuckle.AspNetCore.Annotations;
using System.Security.Cryptography;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("Injection")]
public sealed class InjectionController : ControllerBase
{
    private const string DeviceHeader = "x-hutao-device-id";

    private readonly AppDbContext dbContext;
    private readonly InjectionAccessService accessService;
    private readonly InjectionArtifactStore artifactStore;
    private readonly AppOptions options;

    public InjectionController(AppDbContext dbContext, InjectionAccessService accessService, InjectionArtifactStore artifactStore, AppOptions options)
    {
        this.dbContext = dbContext;
        this.accessService = accessService;
        this.artifactStore = artifactStore;
        this.options = options;
    }

    [Authorize]
    [HttpGet("Status")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [SwaggerOperation(Summary = "查询当前账号与机器的普通注入资格", Description = "需要有效的胡桃通行证 Bearer 凭证和 x-hutao-device-id 请求头。每次实时判断全局或指定机器策略；仅在允许时签发短时 ES256 租约。客户端在离线或非 200 时按不允许处理。")]
    public async Task<IActionResult> GetStatusAsync([FromQuery] string? gameVersion, [FromQuery] int protocolVersion, CancellationToken cancellationToken)
    {
        if (!this.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        if (!TryReadDeviceId(out string deviceId))
        {
            return BadRequest(new { allowed = false, reason = "DeviceIdRequired" });
        }

        if (string.IsNullOrWhiteSpace(gameVersion) || protocolVersion <= 0)
        {
            return BadRequest(new { allowed = false, reason = "InvalidRequest" });
        }

        InjectionAccessDecision decision = await accessService.EvaluateAsync(userId, deviceId, gameVersion, protocolVersion, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed || decision.Artifact is not { } artifact || decision.Lease is null)
        {
            return Ok(new { allowed = false, reason = decision.Reason, mode = decision.Mode.ToString() });
        }

        return Ok(new
        {
            allowed = true,
            reason = decision.Reason,
            mode = decision.Mode.ToString(),
            gameVersion,
            protocolVersion,
            lease = decision.Lease,
            artifact = new
            {
                bundleFileName = artifact.BundleFileName,
                bundleSha256 = artifact.BundleSha256,
                bundleSize = artifact.BundleSize,
                fileName = artifact.Artifact.FileName,
                sha256 = artifact.Artifact.Sha256,
                size = artifact.Artifact.Size,
                fullTrustFileName = artifact.FullTrust.FileName,
                fullTrustSha256 = artifact.FullTrust.Sha256,
                fullTrustSize = artifact.FullTrust.Size,
            },
        });
    }

    [Authorize]
    [HttpGet("Artifact/{gameVersion}")]
    [ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
    [SwaggerOperation(Summary = "下载已授权的注入包", Description = "需要有效的胡桃通行证 Bearer 凭证和 x-hutao-device-id。每次下载都重新检查全局/指定机器策略及账号是否仍已注册；不返回缓存。客户端按状态响应和签名租约校验包与注入 DLL 的 SHA-256。")]
    public async Task<IActionResult> DownloadArtifactAsync(string gameVersion, [FromQuery] int protocolVersion, CancellationToken cancellationToken)
    {
        if (!this.TryGetUserId(out int userId))
        {
            return Unauthorized();
        }

        if (!TryReadDeviceId(out string deviceId))
        {
            return BadRequest(new { reason = "DeviceIdRequired" });
        }

        InjectionAccessDecision decision = await accessService.EvaluateAsync(userId, deviceId, gameVersion, protocolVersion, cancellationToken).ConfigureAwait(false);
        if (!decision.Allowed || decision.Artifact is not { } manifest || !artifactStore.TryGet(gameVersion, out _, out string? bundlePath))
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { reason = decision.Reason });
        }

        Response.Headers.CacheControl = "no-store";
        Response.Headers.Pragma = "no-cache";
        Response.Headers.ETag = $"\"{manifest.BundleSha256}\"";
        FileStream stream = new(bundlePath, FileMode.Open, FileAccess.Read, FileShare.Read, 64 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return File(stream, "application/octet-stream", manifest.BundleFileName, enableRangeProcessing: false);
    }

    [Authorize]
    [HttpGet("Admin/Policy")]
    [SwaggerOperation(Summary = "查询注入开启策略", Description = "仅 IsMaintainer 账号可调用。返回模式、修订号、已发布游戏版本、密钥与产物配置状态，不返回任何私钥。")]
    public async Task<IActionResult> GetPolicyAsync(CancellationToken cancellationToken)
    {
        if (!await IsMaintainerAsync(cancellationToken).ConfigureAwait(false))
        {
            return Forbid();
        }

        InjectionPolicy? policy = await dbContext.InjectionPolicies.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new
        {
            mode = (policy?.Mode ?? InjectionAccessMode.Disabled).ToString(),
            revision = policy?.Revision ?? Guid.Empty,
            availableGameVersions = artifactStore.ListGameVersions(),
            artifactDirectoryConfigured = artifactStore.IsConfigured,
            leaseSigningConfigured = !string.IsNullOrWhiteSpace(options.Injection.LeaseSigningPrivateKeyPkcs8Base64),
            leaseLifetimeSeconds = options.Injection.LeaseLifetimeSeconds,
        });
    }

    [Authorize]
    [HttpPut("Admin/Policy")]
    [RequestSizeLimit(32768)]
    [SwaggerOperation(Summary = "修改全局或指定机器注入策略", Description = "仅 IsMaintainer 账号可调用。Mode 取 Disabled、Global、SelectedMachines；提交读取到的 ExpectedRevision。收到 HTTP 409 后重新读取。下载入口无需重启即遵循新策略。")]
    public async Task<IActionResult> UpdatePolicyAsync([FromBody] InjectionPolicyUpdateRequest request, CancellationToken cancellationToken)
    {
        if (!await IsMaintainerAsync(cancellationToken).ConfigureAwait(false))
        {
            return Forbid();
        }

        if (!Enum.TryParse(request.Mode, ignoreCase: true, out InjectionAccessMode mode) || !Enum.IsDefined(mode))
        {
            return BadRequest(new { error = "InvalidMode" });
        }

        InjectionPolicy? policy = await dbContext.InjectionPolicies.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (policy is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "PolicyUnavailable" });
        }

        if (policy.Revision != request.ExpectedRevision)
        {
            return Conflict(new { error = "RevisionConflict", revision = policy.Revision });
        }

        policy.Mode = mode;
        policy.Revision = Guid.NewGuid();
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { error = "RevisionConflict" });
        }

        return Ok(new { mode = policy.Mode.ToString(), revision = policy.Revision });
    }

    [Authorize]
    [HttpGet("Admin/Machines")]
    [SwaggerOperation(Summary = "列出指定机器注入授权", Description = "仅 IsMaintainer 账号可调用。返回设备标识的 SHA-256 摘要，不返回原始设备号。")]
    public async Task<IActionResult> GetMachinesAsync(CancellationToken cancellationToken)
    {
        if (!await IsMaintainerAsync(cancellationToken).ConfigureAwait(false))
        {
            return Forbid();
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<InjectionMachineGrant> grants = await dbContext.InjectionMachineGrants.AsNoTracking().OrderBy(grant => grant.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new
        {
            machines = grants.Select(grant => new
            {
                deviceHash = grant.DeviceHash,
                note = grant.Note,
                expiresAtUtc = grant.ExpiresAtUtc,
                createdAtUtc = grant.CreatedAtUtc,
                active = grant.ExpiresAtUtc is null || grant.ExpiresAtUtc > now,
            }),
        });
    }

    [Authorize]
    [HttpPost("Admin/Machines")]
    [RequestSizeLimit(32768)]
    [SwaggerOperation(Summary = "新增或更新指定机器注入授权", Description = "仅 IsMaintainer 账号可调用。提交 DeviceId、可选 Note 和 ExpiresAtUtc。服务端只保存设备号的 SHA-256 摘要；到期或删除后下一次状态查询立即拒绝。")]
    public async Task<IActionResult> GrantMachineAsync([FromBody] InjectionMachineGrantRequest request, CancellationToken cancellationToken)
    {
        if (!await IsMaintainerAsync(cancellationToken).ConfigureAwait(false))
        {
            return Forbid();
        }

        string rawDeviceId = request.DeviceId.Trim();
        if (rawDeviceId.Length is < 1 or > 128 || rawDeviceId.Any(char.IsControl))
        {
            return BadRequest(new { error = "InvalidDeviceId" });
        }

        string? note = request.Note?.Trim();
        if (note is { Length: > 200 })
        {
            return BadRequest(new { error = "NoteTooLong" });
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (request.ExpiresAtUtc is { } expiry && expiry <= now)
        {
            return BadRequest(new { error = "ExpiryInPast" });
        }

        string deviceHash = InjectionLeaseIssuer.ComputeDeviceHash(rawDeviceId);
        InjectionMachineGrant? grant = await dbContext.InjectionMachineGrants.SingleOrDefaultAsync(item => item.DeviceHash == deviceHash, cancellationToken).ConfigureAwait(false);
        if (grant is null)
        {
            grant = new InjectionMachineGrant { DeviceHash = deviceHash, CreatedAtUtc = now };
            dbContext.InjectionMachineGrants.Add(grant);
        }

        grant.Note = string.IsNullOrWhiteSpace(note) ? null : note;
        grant.ExpiresAtUtc = request.ExpiresAtUtc;
        await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new { deviceHash = grant.DeviceHash, note = grant.Note, expiresAtUtc = grant.ExpiresAtUtc, createdAtUtc = grant.CreatedAtUtc });
    }

    [Authorize]
    [HttpDelete("Admin/Machines/{deviceHash}")]
    [SwaggerOperation(Summary = "撤销指定机器注入授权", Description = "仅 IsMaintainer 账号可调用。deviceHash 为管理列表返回的 64 位 SHA-256 摘要。撤销对下一次状态查询和下载立即生效。")]
    public async Task<IActionResult> RevokeMachineAsync(string deviceHash, CancellationToken cancellationToken)
    {
        if (!await IsMaintainerAsync(cancellationToken).ConfigureAwait(false))
        {
            return Forbid();
        }

        if (deviceHash.Length != 64 || !deviceHash.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
        {
            return BadRequest(new { error = "InvalidDeviceHash" });
        }

        int removed = await dbContext.InjectionMachineGrants.Where(grant => grant.DeviceHash == deviceHash.ToLowerInvariant()).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return removed > 0 ? NoContent() : NotFound();
    }

    private bool TryReadDeviceId(out string deviceId)
    {
        deviceId = Request.Headers[DeviceHeader].ToString().Trim();
        return deviceId.Length is >= 1 and <= 128 && !deviceId.Any(char.IsControl);
    }

    private async Task<bool> IsMaintainerAsync(CancellationToken cancellationToken)
    {
        return this.TryGetUserId(out int userId) && await dbContext.Users.AsNoTracking().AnyAsync(user => user.Id == userId && user.IsMaintainer, cancellationToken).ConfigureAwait(false);
    }
}
