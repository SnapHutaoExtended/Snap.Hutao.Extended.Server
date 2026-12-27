// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Service.Authorization;

public interface IPassportRegistrationVerification
{
    Task<bool> TryConsumeRegistrationCodeAsync(string normalizedUserName, string code);
}
