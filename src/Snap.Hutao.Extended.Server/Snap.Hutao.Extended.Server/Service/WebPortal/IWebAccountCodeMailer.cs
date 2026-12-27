// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Service.WebPortal;

public interface IWebAccountCodeMailer
{
    Task SendWebAccountCodeAsync(string address, string code, WebAccountCodePurpose purpose, bool chinese, CancellationToken cancellationToken);
}
