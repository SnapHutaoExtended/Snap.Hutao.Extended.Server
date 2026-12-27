// Copyright (c) SnapHutaoExtended. All rights reserved.
// Licensed under the MIT license.

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using MySqlConnector;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.HardChallenge;
using Snap.Hutao.Extended.Server.Service.HardChallenge;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed partial class WebPortalHttpTests
{
    [Fact]
    public Task HardChallengeDeduplicatesAndSeparatesModesAndPeriods()
    {
        return TestHardChallengeAsync(false);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public Task HardChallengeDeduplicatesAndSeparatesModesAndPeriodsOnMySql()
    {
        return TestHardChallengeAsync(true);
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL")]
    public async Task HardChallengeMigrationPreservesExistingAccounts()
    {
        const string previous = "20261210000000_AddWebGithubSettings";
        MySqlConnectionStringBuilder connection = new(Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")!)
        {
            Database = "hutao_hc_" + Guid.NewGuid().ToString("N")[..20],
        };
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0))).Options;
        await using AppDbContext database = new(options);
        try
        {
            await database.Database.MigrateAsync(previous);
            database.Users.Add(new() { UserName = "preserved@example.com" });
            await database.SaveChangesAsync();
            await database.Database.MigrateAsync();
            Assert.False(database.Database.HasPendingModelChanges());
            Assert.False(await database.HardChallengeRecords.AnyAsync());
            Assert.Equal(1, await database.Users.CountAsync());
            await database.Database.MigrateAsync(previous);
            Assert.Equal(1, await database.Users.CountAsync());
            await database.Database.MigrateAsync();
            Assert.False(await database.HardChallengeRecords.AnyAsync());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }

    private static async Task TestHardChallengeAsync(bool mysql)
    {
        using ExportTestEnvironment environment = new(mysql: mysql);
        DirectoryInfo root = Directory.CreateTempSubdirectory("hutao-challenge-");
        try
        {
            string folder = Directory.CreateDirectory(Path.Combine(root.FullName, "Genshin", "CHS")).FullName;
            DateTimeOffset now = DateTimeOffset.UtcNow;
            HardChallengeSchedule[] periods =
            [
                new(91, now.AddDays(-40), now.AddDays(-30)),
                new(94, now.AddDays(-30), now.AddDays(-1)),
                new(97, now.AddDays(-1), now.AddDays(30)),
                new(99, now.AddDays(30), now.AddDays(60)),
            ];
            await File.WriteAllTextAsync(Path.Combine(folder, "HardChallengeSchedule.json"), JsonSerializer.Serialize(periods));
            environment.Options.MetadataSnapshotDirectory = root.FullName;
            await using WebApplication app = await CreateServerAsync(environment, configure: services => services.AddScoped<HardChallengeService>());
            using HttpClient client = app.GetTestClient();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Snap Hutao/2.1.10.0");
            JsonElement empty = await ReadAsync(false);
            Assert.Equal(97, empty.GetProperty("ScheduleId").GetInt32());
            Assert.Empty(empty.GetProperty("SinglePlayer").GetProperty("AvatarRates").EnumerateArray());

            const string first = "100000004";
            const string second = "100000005";
            HardChallengeEntry solo = new(6, 123, [10000001, 10000002, 10000001]);
            HardChallengeEntry multi = new(5, 145, [10000002, 10000003]);
            await SubmitAsync(new(91, first, solo, null), false);
            await SubmitAsync(new(99, first, solo, null), false);
            await SubmitAsync(new(97, first, null, null), false);
            await SubmitAsync(new(97, first, solo with { Seconds = 0 }, null), false);
            await SubmitAsync(new(97, first, solo with { Difficulty = 7 }, null), false);
            await SubmitAsync(new(97, first, solo with { AvatarIds = [123] }, null), false);
            await SubmitAsync(new(94, first, multi, null));
            await SubmitAsync(new(97, first, solo, multi));
            await SubmitAsync(new(97, first, solo with { Seconds = 111 }, null));
            await SubmitAsync(new(97, second, solo with { AvatarIds = [10000001, 10000003] }, null));

            JsonElement current = await ReadAsync(false);
            Assert.Equal(2, current.GetProperty("RecordTotal").GetInt32());
            JsonElement singles = current.GetProperty("SinglePlayer");
            Assert.Equal(2, singles.GetProperty("PlayerCount").GetInt32());
            JsonElement row = Assert.Single(singles.GetProperty("Difficulties").EnumerateArray());
            Assert.Equal(6, row.GetProperty("Difficulty").GetInt32());
            Assert.Equal(2, row.GetProperty("PlayerCount").GetInt32());
            Assert.Equal(117, row.GetProperty("AverageSeconds").GetDouble());
            Assert.Equal(111, row.GetProperty("FastestSeconds").GetInt32());
            Assert.Equal(new[] { 1D, 0.5D, 0.5D }, singles.GetProperty("AvatarRates").EnumerateArray().Select(avatar => avatar.GetProperty("Rate").GetDouble()));
            Assert.Equal(1, current.GetProperty("MultiPlayer").GetProperty("PlayerCount").GetInt32());
            JsonElement last = await ReadAsync(true);
            Assert.Equal(94, last.GetProperty("ScheduleId").GetInt32());
            Assert.Equal(1, last.GetProperty("RecordTotal").GetInt32());
            Assert.Equal(4, await environment.Context.HardChallengeRecords.CountAsync());
            Assert.Equal(3, await environment.Context.HardChallengeRecords.Select(record => record.PlayerKey).Distinct().CountAsync());
            Assert.DoesNotContain(first, current.GetRawText());
            Assert.DoesNotContain("PlayerKey", current.GetRawText());

            async Task<JsonElement> ReadAsync(bool previous)
            {
                using HttpResponseMessage response = await client.GetAsync("/HardChallenge/Statistics?Last=" + previous);
                response.EnsureSuccessStatusCode();
                return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("data");
            }

            async Task SubmitAsync(HardChallengeSubmission sample, bool accepted = true)
            {
                using HttpResponseMessage response = await client.PostAsJsonAsync("/HardChallenge/Upload", sample);
                response.EnsureSuccessStatusCode();
                Assert.Equal(accepted, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("retcode").GetInt32() == 0);
            }
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }
}
