// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Cors;
using Snap.Hutao.Extended.Server.Controller.Filter;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Injection;
using Snap.Hutao.Extended.Server.Model.Injection;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service.Injection;
using Snap.Hutao.Extended.Server.Service.WebPortal;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[ApiExplorerSettings(IgnoreApi = true)]
[DisableCors]
[Authorize(Policy = WebPortalAuthentication.MaintainerPolicy)]
[TypeFilter(typeof(ClientUserAgentAntiforgeryFilter))]
[Route("api/web/maintenance/injection")]
[RequestSizeLimit(32768)]
public sealed class WebInjectionAdminController : ControllerBase
{
    private readonly AppDbContext dbContext;
    private readonly InjectionArtifactStore artifactStore;
    private readonly AppOptions options;

    public WebInjectionAdminController(AppDbContext dbContext, InjectionArtifactStore artifactStore, AppOptions options)
    {
        this.dbContext = dbContext;
        this.artifactStore = artifactStore;
        this.options = options;
    }

    [HttpGet]
    [SwaggerOperation(Summary = "查看普通注入控制台状态", Description = "使用维护者网页会话。返回策略模式、修订号、机器白名单和服务端产物配置状态。")]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        InjectionPolicy? policy = await dbContext.InjectionPolicies.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        List<InjectionMachineGrant> grants = await dbContext.InjectionMachineGrants.AsNoTracking().OrderBy(grant => grant.Id).ToListAsync(cancellationToken).ConfigureAwait(false);
        return Ok(new
        {
            mode = (policy?.Mode ?? InjectionAccessMode.Disabled).ToString(),
            revision = policy?.Revision ?? Guid.Empty,
            availableGameVersions = artifactStore.ListGameVersions(),
            artifactDirectoryConfigured = artifactStore.IsConfigured,
            leaseSigningConfigured = !string.IsNullOrWhiteSpace(options.Injection.LeaseSigningPrivateKeyPkcs8Base64),
            leaseLifetimeSeconds = options.Injection.LeaseLifetimeSeconds,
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

    [HttpPut("policy")]
    [SwaggerOperation(Summary = "修改普通注入策略", Description = "使用维护者网页会话并附带 X-Hutao-CSRF。Mode 为 Disabled、Global 或 SelectedMachines；提交当前 ExpectedRevision，冲突时重新读取。")]
    public async Task<IActionResult> UpdatePolicyAsync([FromBody] InjectionPolicyUpdateRequest request, CancellationToken cancellationToken)
    {
        if (!Enum.TryParse(request.Mode, ignoreCase: true, out InjectionAccessMode mode) || !Enum.IsDefined(mode))
        {
            return BadRequest(new { error = "injectionInvalid" });
        }

        InjectionPolicy? policy = await dbContext.InjectionPolicies.SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        if (policy is null)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "unavailable" });
        }

        if (policy.Revision != request.ExpectedRevision)
        {
            return Conflict(new { error = "injectionConflict", revision = policy.Revision });
        }

        policy.Mode = mode;
        policy.Revision = Guid.NewGuid();
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Conflict(new { error = "injectionConflict" });
        }

        return Ok(new { mode = policy.Mode.ToString(), revision = policy.Revision });
    }

    [HttpPost("machines")]
    [SwaggerOperation(Summary = "新增或更新机器白名单", Description = "使用维护者网页会话并附带 X-Hutao-CSRF。提交 DeviceId、可选 Note 和 ExpiresAtUtc；服务端只保存设备标识的 SHA-256 摘要。")]
    public async Task<IActionResult> GrantMachineAsync([FromBody] InjectionMachineGrantRequest request, CancellationToken cancellationToken)
    {
        string rawDeviceId = request.DeviceId.Trim();
        if (rawDeviceId.Length is < 1 or > 128 || rawDeviceId.Any(char.IsControl))
        {
            return BadRequest(new { error = "injectionInvalid" });
        }

        string? note = request.Note?.Trim();
        if (note is { Length: > 200 })
        {
            return BadRequest(new { error = "injectionInvalid" });
        }

        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (request.ExpiresAtUtc is { } expiry && expiry <= now)
        {
            return BadRequest(new { error = "injectionInvalid" });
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

    [HttpDelete("machines/{deviceHash}")]
    [SwaggerOperation(Summary = "撤销机器白名单", Description = "使用维护者网页会话并附带 X-Hutao-CSRF。deviceHash 为机器列表返回的 64 位 SHA-256 摘要。")]
    public async Task<IActionResult> RevokeMachineAsync(string deviceHash, CancellationToken cancellationToken)
    {
        if (deviceHash.Length != 64 || !deviceHash.All(static c => c is >= '0' and <= '9' or >= 'a' and <= 'f' or >= 'A' and <= 'F'))
        {
            return BadRequest(new { error = "injectionInvalid" });
        }

        int removed = await dbContext.InjectionMachineGrants.Where(grant => grant.DeviceHash == deviceHash.ToLowerInvariant()).ExecuteDeleteAsync(cancellationToken).ConfigureAwait(false);
        return removed > 0 ? NoContent() : NotFound(new { error = "notFound" });
    }
}
