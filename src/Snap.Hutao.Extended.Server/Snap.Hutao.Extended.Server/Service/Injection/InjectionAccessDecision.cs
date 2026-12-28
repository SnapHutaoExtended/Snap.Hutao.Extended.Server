// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


using Snap.Hutao.Extended.Server.Model.Entity.Injection;

namespace Snap.Hutao.Extended.Server.Service.Injection;

public sealed class InjectionAccessDecision
{
    public bool Allowed { get; init; }

    public string Reason { get; init; } = string.Empty;

    public InjectionAccessMode Mode { get; init; }

    public string? Lease { get; init; }

    public InjectionArtifactManifest? Artifact { get; init; }

    public static InjectionAccessDecision Denied(string reason, InjectionAccessMode mode = InjectionAccessMode.Disabled)
    {
        return new() { Allowed = false, Reason = reason, Mode = mode };
    }

    public static InjectionAccessDecision Permit(InjectionAccessMode mode, InjectionArtifactManifest artifact, string lease)
    {
        return new() { Allowed = true, Reason = "Allowed", Mode = mode, Artifact = artifact, Lease = lease };
    }
}
