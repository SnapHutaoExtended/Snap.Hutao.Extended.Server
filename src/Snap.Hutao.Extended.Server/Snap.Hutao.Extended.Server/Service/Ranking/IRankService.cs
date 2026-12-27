// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Model.Upload;

namespace Snap.Hutao.Extended.Server.Service.Ranking;

public interface IRankService
{
    Task<long> ClearRanksAsync();

    Task<Rank> RetriveRankAsync(string uid);

    Task SaveRankAsync(string uid, SimpleRank damage, SimpleRank? takeDamage);
}