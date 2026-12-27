// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Legacy;

namespace Snap.Hutao.Extended.Server.Service.Ranking;

public sealed class NullRankService : IRankService
{
    public Task<Rank> RetrieveRankAsync(string uid)
    {
        return Task.FromResult(new Rank(null, null));
    }
}
