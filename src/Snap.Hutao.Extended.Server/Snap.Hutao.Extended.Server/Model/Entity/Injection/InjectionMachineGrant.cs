// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


namespace Snap.Hutao.Extended.Server.Model.Entity.Injection;

[Table("injection_machine_grant")]
public sealed class InjectionMachineGrant
{
    [DatabaseGenerated(DatabaseGeneratedOption.Identity)]
    public long Id { get; set; }

    [MaxLength(64)]
    public string DeviceHash { get; set; } = string.Empty;

    [MaxLength(200)]
    public string? Note { get; set; }

    public DateTimeOffset? ExpiresAtUtc { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
}
