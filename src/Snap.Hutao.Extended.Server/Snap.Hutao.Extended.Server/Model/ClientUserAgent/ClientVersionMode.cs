// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Model.ClientUserAgent;

[JsonConverter(typeof(JsonStringEnumConverter<ClientVersionMode>))]
public enum ClientVersionMode
{
    Any,
    GreaterThan,
    Range,
}
