// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.


namespace Snap.Hutao.Extended.Server.Model.Entity.Injection;

[Table("injection_policy")]
public sealed class InjectionPolicy
{
    public const int SingletonId = 1;

    [DatabaseGenerated(DatabaseGeneratedOption.None)]
    public int Id { get; set; } = SingletonId;

    public InjectionAccessMode Mode { get; set; } = InjectionAccessMode.Disabled;

    [ConcurrencyCheck]
    public Guid Revision { get; set; } = Guid.Empty;
}
