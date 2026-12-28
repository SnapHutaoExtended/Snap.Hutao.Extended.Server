// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


namespace Snap.Hutao.Extended.Server.Model.Injection;

public sealed class InjectionPolicyUpdateRequest
{
    public string Mode { get; set; } = string.Empty;

    public Guid ExpectedRevision { get; set; }
}

public sealed class InjectionMachineGrantRequest
{
    public string DeviceId { get; set; } = string.Empty;

    public string? Note { get; set; }

    public DateTimeOffset? ExpiresAtUtc { get; set; }
}
