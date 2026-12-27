// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.WebPortal;

public sealed class BenefitGrantRequest
{
    public Guid OperationId { get; set; }

    public string? Service { get; set; }

    public int Days { get; set; }
}
