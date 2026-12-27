// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.WebPortal;

public sealed class WebPasswordRegistration : WebRegistration
{
    [Required]
    [StringLength(1024, MinimumLength = 8)]
    public string Password { get; init; } = default!;
}
