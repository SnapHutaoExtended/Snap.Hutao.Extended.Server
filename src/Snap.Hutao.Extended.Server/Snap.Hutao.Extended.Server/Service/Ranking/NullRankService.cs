// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Model.Upload;

namespace Snap.Hutao.Extended.Server.Service.Ranking;

public sealed class NullRankService : IRankService
{
    public Task<long> ClearRanksAsync()
    {
        return Task.FromResult(0L);
    }

    public Task<Rank> RetriveRankAsync(string uid)
    {
        return Task.FromResult(default(Rank)!);
    }

    public Task SaveRankAsync(string uid, SimpleRank damage, SimpleRank? takeDamage)
    {
        return Task.CompletedTask;
    }
}