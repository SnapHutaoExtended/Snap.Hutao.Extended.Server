// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


namespace Snap.Hutao.Extended.Server.Option;

public sealed class InjectionOptions
{
    public string? ArtifactDirectory { get; set; }

    public string? LeaseSigningPrivateKeyPkcs8Base64 { get; set; }

    public int LeaseLifetimeSeconds { get; set; } = 120;
}
