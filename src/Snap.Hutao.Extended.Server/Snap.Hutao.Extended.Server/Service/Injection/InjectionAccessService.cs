// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.Injection;
using System.Text.RegularExpressions;

namespace Snap.Hutao.Extended.Server.Service.Injection;

public sealed partial class InjectionAccessService
{
    private const int SupportedProtocolVersion = 1;

    private readonly AppDbContext dbContext;
    private readonly InjectionArtifactStore artifactStore;
    private readonly InjectionLeaseIssuer leaseIssuer;

    public InjectionAccessService(AppDbContext dbContext, InjectionArtifactStore artifactStore, InjectionLeaseIssuer leaseIssuer)
    {
        this.dbContext = dbContext;
        this.artifactStore = artifactStore;
        this.leaseIssuer = leaseIssuer;
    }

    public async Task<InjectionAccessDecision> EvaluateAsync(int userId, string rawDeviceId, string gameVersion, int protocolVersion, CancellationToken cancellationToken)
    {
        if (!GameVersionRegex().IsMatch(gameVersion) || protocolVersion <= 0)
        {
            return InjectionAccessDecision.Denied("InvalidRequest");
        }

        bool registered = await dbContext.Users.AsNoTracking().AnyAsync(user => user.Id == userId, cancellationToken).ConfigureAwait(false);
        if (!registered)
        {
            return InjectionAccessDecision.Denied("AccountRequired");
        }

        InjectionPolicy? policy = await dbContext.InjectionPolicies.AsNoTracking().SingleOrDefaultAsync(cancellationToken).ConfigureAwait(false);
        InjectionAccessMode mode = policy?.Mode ?? InjectionAccessMode.Disabled;
        if (mode == InjectionAccessMode.Disabled)
        {
            return InjectionAccessDecision.Denied("Disabled", mode);
        }

        if (mode == InjectionAccessMode.SelectedMachines)
        {
            string deviceHash = InjectionLeaseIssuer.ComputeDeviceHash(rawDeviceId);
            DateTimeOffset now = DateTimeOffset.UtcNow;
            List<InjectionMachineGrant> grants = await dbContext.InjectionMachineGrants.AsNoTracking().Where(grant => grant.DeviceHash == deviceHash).ToListAsync(cancellationToken).ConfigureAwait(false);
            if (!grants.Any(grant => grant.ExpiresAtUtc is null || grant.ExpiresAtUtc > now))
            {
                return InjectionAccessDecision.Denied("DeviceNotEnabled", mode);
            }
        }

        if (!artifactStore.TryGet(gameVersion, out InjectionArtifactManifest? manifest, out string? _))
        {
            return InjectionAccessDecision.Denied("ArtifactUnavailable", mode);
        }

        if (protocolVersion != SupportedProtocolVersion)
        {
            return InjectionAccessDecision.Denied("ClientUpdateRequired", mode);
        }

        string? lease = leaseIssuer.Issue(userId, rawDeviceId, gameVersion, protocolVersion, manifest.Artifact.Sha256);
        if (lease is null)
        {
            return InjectionAccessDecision.Denied("ServiceUnavailable", mode);
        }

        return InjectionAccessDecision.Permit(mode, manifest, lease);
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex GameVersionRegex();
}
