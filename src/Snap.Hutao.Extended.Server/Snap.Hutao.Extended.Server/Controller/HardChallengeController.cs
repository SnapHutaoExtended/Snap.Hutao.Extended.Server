// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Extended.Server.Model.HardChallenge;
using Snap.Hutao.Extended.Server.Model.Response;
using Snap.Hutao.Extended.Server.Service.HardChallenge;
using Swashbuckle.AspNetCore.Annotations;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(GroupName = "HardChallenge")]
public sealed class HardChallengeController(HardChallengeService service) : ControllerBase
{
    [HttpGet("Statistics")]
    [SwaggerOperation(Summary = "获取幽境危战统计", Description = """
        Last 为 true 时查询上期。RecordTotal 为去重账号数。单人和多人独立计算，以各自通关人数为角色使用率的分母。
        每个账号每种模式只计入一个最高通关难度。用时为秒。无样本时返回空列表。
        """)]
    public async Task<IActionResult> GetStatisticsAsync([FromQuery] bool last = false, CancellationToken token = default)
    {
        uint schedule = await service.GetScheduleIdAsync(last, token).ConfigureAwait(false);
        if (schedule == 0)
        {
            return Model.Response.Response.Fail(ReturnCode.NotCurrentSchedule, "当前没有对应的幽境危战期次");
        }

        HardChallengeStatistics result = await service.ReadAsync(schedule, token).ConfigureAwait(false);
        return Response<HardChallengeStatistics>.Success("获取幽境危战统计数据成功", result);
    }

    [HttpPost("Upload")]
    [RequestSizeLimit(8192)]
    [SwaggerOperation(Summary = "手动提交幽境危战通关记录", Description = """
        仅接受当期或上期的期号、游戏 UID、各模式最高通关难度、总用时和出场角色编号。
        UID 仅用于计算分期去重标识。重复提交覆盖该模式的旧样本，未提交的模式保持不变。
        """)]
    public async Task<IActionResult> UploadAsync([FromBody] HardChallengeSubmission submission, CancellationToken token)
    {
        if (!submission.Validate())
        {
            return Model.Response.Response.Fail(ReturnCode.InvalidUploadData, "请提交完整的通关记录");
        }

        uint id = submission.ScheduleId;
        if (id == 0 || (id != await service.GetScheduleIdAsync(false, token).ConfigureAwait(false)
            && id != await service.GetScheduleIdAsync(true, token).ConfigureAwait(false)))
        {
            return Model.Response.Response.Fail(ReturnCode.NotCurrentSchedule, "仅支持本期和上期的通关记录");
        }

        await service.SaveAsync(submission, token).ConfigureAwait(false);
        return Model.Response.Response.Success("数据提交成功");
    }
}
