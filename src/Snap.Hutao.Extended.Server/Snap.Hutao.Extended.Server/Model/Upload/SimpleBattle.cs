// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.Upload;

public sealed class SimpleBattle
{
    public int Index { get; set; }

    public List<int> Avatars { get; set; } = default!;
}