// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.WebPortal;

public sealed class WebRedeemRequest
{
    [Required]
    [StringLength(128)]
    public string Code { get; init; } = string.Empty;
}
