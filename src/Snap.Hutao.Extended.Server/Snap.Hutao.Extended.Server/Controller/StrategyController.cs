// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.Legacy;
using Snap.Hutao.Extended.Server.Model.Response;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("strategy")]
[ApiExplorerSettings(IgnoreApi = true)]
public sealed class StrategyController : ControllerBase
{
    [HttpGet("all")]
    [SwaggerOperation(Summary = "查询角色攻略目录", Description = "按角色编号列出已核实的米游社与 HoYoLAB 攻略编号。")]
    public IActionResult All()
    {
        return Response<IReadOnlyDictionary<int, AvatarStrategy>>.Success("获取攻略目录成功", AvatarStrategy.Catalog);
    }

    [HttpGet("item")]
    [SwaggerOperation(Summary = "查询单个角色攻略", Description = "以 item_id 指定角色编号。找不到对应条目时返回空字典。")]
    public IActionResult Item([FromQuery(Name = "item_id")] int itemId)
    {
        Dictionary<int, AvatarStrategy> result = [];
        if (AvatarStrategy.Catalog.TryGetValue(itemId, out AvatarStrategy? entry))
        {
            result[itemId] = entry;
        }

        return Response<Dictionary<int, AvatarStrategy>>.Success("获取攻略成功", result);
    }
}
