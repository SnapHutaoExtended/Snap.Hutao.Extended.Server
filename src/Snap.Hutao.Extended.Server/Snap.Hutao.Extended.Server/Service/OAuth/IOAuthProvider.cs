// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Entity.Passport;

namespace Snap.Hutao.Extended.Server.Service.OAuth;

public interface IOAuthProvider
{
    Task<string> RequestAuthUrlAsync(string state, string codeChallenge, bool register);

    // public use
    Task<bool> RefreshTokenAsync(OAuthBindIdentity identity);
}