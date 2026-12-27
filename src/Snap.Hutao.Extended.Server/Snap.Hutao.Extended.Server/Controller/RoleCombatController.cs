// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Storage;
using Snap.Hutao.Extended.Server.Extension;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity.RoleCombat;
using Snap.Hutao.Extended.Server.Model.Response;
using Snap.Hutao.Extended.Server.Model.RoleCombat;
using Snap.Hutao.Extended.Server.Service.RoleCombat;
using Swashbuckle.AspNetCore.Annotations;
using System.Collections.Concurrent;

namespace Snap.Hutao.Extended.Server.Controller;

[ApiController]
[Route("[controller]")]
[ApiExplorerSettings(GroupName = "RoleCombat")]
public class RoleCombatController
{
    private static readonly ConcurrentDictionary<string, UploadToken> UploadingUids = new();

    private readonly AppDbContext appDbContext;
    private readonly IMemoryCache memoryCache;
    private readonly RoleCombatService statistics;

    public RoleCombatController(IServiceProvider serviceProvider)
    {
        appDbContext = serviceProvider.GetRequiredService<AppDbContext>();
        memoryCache = serviceProvider.GetRequiredService<IMemoryCache>();
        statistics = serviceProvider.GetRequiredService<RoleCombatService>();
    }

    [HttpPost("Upload")]
    [SwaggerOperation(Summary = "提交当期幻想真境剧诗候选角色", Description = """
        手动提交当前期号和候选角色。相同 UID 的重复提交覆盖本期样本，每位角色每个账号只计一次。
        """)]
    public async Task<IActionResult> Upload([FromBody] SimpleRoleCombatRecord record)
    {
        if (memoryCache.TryGetValue(RoleCombatService.Working, out _))
        {
            return Response.Fail(ReturnCode.ComputingStatistics, "正在计算统计数据", ServerKeys.ServerRecordComputingStatistics);
        }

        if (record.ScheduleId != RoleCombatScheduleId.GetForNow())
        {
            return Response.Fail(ReturnCode.NotCurrentSchedule, "非当前剧演数据", ServerKeys.ServerRecordNotCurrentSchedule);
        }

        if (!record.Validate())
        {
            return Response.Fail(ReturnCode.InvalidUploadData, "无效的提交数据", ServerKeys.ServerRecordInvalidData);
        }

        if (!UploadingUids.TryAdd(record.Uid, default))
        {
            return Response.Fail(ReturnCode.PreviousRequestNotCompleted, "该UID的请求尚在处理", ServerKeys.ServerRecordPreviousRequestNotCompleted);
        }

        try
        {
            long start = RoleCombatScheduleId.StartOfPeriod(DateTimeOffset.UtcNow).ToUnixTimeSeconds();
            await using IDbContextTransaction transaction = await appDbContext.Database.BeginTransactionAsync().ConfigureAwait(false);
            var previous = appDbContext.RoleCombatRecords.Where(r => r.Uid == record.Uid && r.UploadTime >= start);
            await appDbContext.RoleCombatAvatars.Where(a => previous.Any(r => r.PrimaryId == a.RecordId)).ExecuteDeleteAsync().ConfigureAwait(false);
            await previous.ExecuteDeleteAsync().ConfigureAwait(false);
            RoleCombatRecord newRecord = new()
            {
                Uid = record.Uid,
                Uploader = record.Identity,
                UploadTime = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
                Avatars = record.BackupAvatars.Distinct().Select(id => new RoleCombatAvatar { AvatarId = id }).ToList(),
            };
            await appDbContext.RoleCombatRecords.AddAndSaveAsync(newRecord).ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
            memoryCache.Remove(RoleCombatService.CacheKey(record.ScheduleId));
            return Response.Success("数据提交成功");
        }
        finally
        {
            UploadingUids.TryRemove(record.Uid, out _);
        }
    }

    [HttpGet("Statistics")]
    [SwaggerOperation(Summary = "读取幻想真境剧诗候选角色统计", Description = """
        Last 为 true 时读取上期快照。每个角色的比率为选择该角色的独立 UID 数除以本期样本数。
        无记录时返回对应期号、零份样本和空列表。
        """)]
    public async Task<IActionResult> GetStatisticsAsync([FromQuery(Name = "Last")] bool last = false, CancellationToken token = default)
    {
        RoleCombatStatisticsItem data = await statistics.ReadAsync(last, token).ConfigureAwait(false);
        return Response<RoleCombatStatisticsItem>.Success("获取剧演统计数据成功", data);
    }

    private readonly struct UploadToken;
}
