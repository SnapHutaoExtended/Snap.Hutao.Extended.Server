// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Extended.Server.Service.GachaLog;

public enum GachaLogSaveResultKind
{
    Ok,
    UidPerUserLimitExceeded,
    InvalidGachaItemDetected,
    DatebaseOperationFailed,
}