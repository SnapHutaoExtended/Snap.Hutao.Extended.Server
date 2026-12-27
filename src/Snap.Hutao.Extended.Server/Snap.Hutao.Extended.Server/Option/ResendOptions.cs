// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Option;

public sealed class ResendOptions
{
    public bool Enabled { get; set; }

    public string? ApiKey { get; set; }

    public string? ProxyAddress { get; set; }

    public string EmailAddress { get; set; } = string.Empty;

    public string DisplayName { get; set; } = "Snap Hutao Extended";
}
