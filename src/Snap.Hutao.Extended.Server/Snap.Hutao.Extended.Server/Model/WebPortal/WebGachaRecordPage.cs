// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.WebPortal;

public sealed class WebGachaRecordPage
{
    public required List<WebGachaRecord> Items { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.Never)]
    public string? NextBeforeId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public WebCapturingRadiance? CapturingRadiance { get; init; }
}
