// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MySqlConnector;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Metadata;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service.Metadata;
using Xunit;

namespace Snap.Hutao.Extended.Server.Tests;

public sealed class MetadataRefreshTests
{
    [Fact]
    public async Task UnchangedJsonIsNotRewrittenAndOnlyTheTargetLocaleChanges()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        await connection.OpenAsync();
        using MetadataDbContext database = new(new DbContextOptionsBuilder<MetadataDbContext>().UseSqlite(connection).Options);
        await database.Database.EnsureCreatedAsync();
        database.NameCards.AddRange(
            new MetadataNameCard { Locale = "CHS", Id = 1, Name = "old", Pictures = """{"a":1,"b":[2]}""" },
            new MetadataNameCard { Locale = "EN", Id = 1, Name = "retained", Pictures = "[]" });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        IQueryable<MetadataNameCard> scope = database.NameCards.Where(x => x.Locale == "CHS");
        var card = new MetadataNameCard { Locale = "CHS", Id = 1, Name = "old", Pictures = """{ "b": [2], "a": 1 }""" };
        Assert.Equal(0, await MetadataTableUpdater.ApplyAsync(database, scope, [card], x => x.Id, default));
        card.Name = "new";
        Assert.Equal(1, await MetadataTableUpdater.ApplyAsync(database, scope, [card], x => x.Id, default));
        Assert.Equal("new", await scope.Select(x => x.Name).SingleAsync());
        card.Pictures = """{"b":[3],"a":1}""";
        Assert.Equal(1, await MetadataTableUpdater.ApplyAsync(database, scope, [card], x => x.Id, default));
        Assert.Equal(card.Pictures, await scope.Select(x => x.Pictures).SingleAsync());
        card.Id = 2;
        Assert.Equal(2, await MetadataTableUpdater.ApplyAsync(database, scope, [card], x => x.Id, default));
        Assert.Equal("retained", await database.NameCards.Where(x => x.Locale == "EN").Select(x => x.Name).SingleAsync());
        Assert.Empty(database.ChangeTracker.Entries());
        await Assert.ThrowsAsync<InvalidDataException>(() => MetadataTableUpdater.ApplyAsync(database, scope, [], x => x.Id, default));
        await Assert.ThrowsAsync<ArgumentException>(() => MetadataTableUpdater.ApplyAsync(database, scope, [card, card], x => x.Id, default));
        Assert.Equal(2u, await scope.Select(x => x.Id).SingleAsync());
    }

    [Fact]
    public async Task FailedLocaleRollsBackEarlierTablesAndCancellationIsNotSuccess()
    {
        using SqliteConnection connection = new("Data Source=:memory:");
        await connection.OpenAsync();
        using MetadataDbContext database = new(new DbContextOptionsBuilder<MetadataDbContext>().UseSqlite(connection).Options);
        using AppDbContext app = new(new DbContextOptionsBuilder<AppDbContext>().Options);
        await database.Database.EnsureCreatedAsync();
        database.Database.SetCommandTimeout(17);
        database.Achievements.Add(new MetadataAchievement { Locale = "CHS", Id = 1, Version = "old", FinishReward = "[]" });
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();
        int writes = 0;
        database.SavedChanges += (_, e) => writes += e.EntitiesSavedCount;
        DirectoryInfo snapshot = Directory.CreateTempSubdirectory("hutao-refresh-");
        try
        {
            string folder = snapshot.CreateSubdirectory("Genshin/CHS").FullName;
            Directory.CreateDirectory(Path.Combine(folder, "Avatar"));
            await File.WriteAllTextAsync(Path.Combine(folder, "Meta.json"), """{"Avatar/1":"fixture"}""");
            await File.WriteAllTextAsync(Path.Combine(folder, "Avatar/1.json"), """{"Id":1}""");
            await File.WriteAllTextAsync(Path.Combine(folder, "Achievement.json"), """[{"Id":1,"Version":"new","FinishReward":[]}]""");
            await File.WriteAllTextAsync(Path.Combine(folder, "AchievementGoal.json"), "[]");
            var service = new MetadataRefreshService(NullLogger<MetadataRefreshService>.Instance, app, database, new AppOptions { MetadataSnapshotDirectory = snapshot.FullName });
            var error = await Assert.ThrowsAsync<AggregateException>(() => service.RefreshAllAsync());
            Assert.Contains(error.InnerExceptions, x => x is InvalidDataException);
            Assert.Equal(1, writes);
            Assert.Empty(database.ChangeTracker.Entries());
            Assert.Equal("old", await database.Achievements.Select(x => x.Version).SingleAsync());
            Assert.Equal(17, database.Database.GetCommandTimeout());
            File.Delete(Path.Combine(folder, "Avatar/1.json"));
            error = await Assert.ThrowsAsync<AggregateException>(() => service.RefreshAllAsync());
            Assert.Contains(error.InnerExceptions, x => x is InvalidDataException && x.Message.Contains("avatar"));
            Assert.Equal(1, writes);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.RefreshAllAsync(new CancellationToken(true)));
        }
        finally
        {
            snapshot.Delete(true);
        }
    }

    [ExportIntegrationFact("HUTAO_EXPORT_TEST_MYSQL", "HUTAO_METADATA_TEST_SNAPSHOT")]
    public async Task CompleteSnapshotIsIdempotentOnMySql()
    {
        var connection = new MySqlConnectionStringBuilder(Environment.GetEnvironmentVariable("HUTAO_EXPORT_TEST_MYSQL")
            ?? throw new InvalidOperationException("An isolated MySQL test instance is required."))
        {
            Database = "hutao_snapshot_" + Guid.NewGuid().ToString("N")[..18],
        };
        using MetadataDbContext database = new(new DbContextOptionsBuilder<MetadataDbContext>()
            .UseMySql(connection.ConnectionString, new MySqlServerVersion(new Version(8, 4, 0))).Options);
        using AppDbContext app = new(new DbContextOptionsBuilder<AppDbContext>().Options);
        var options = new AppOptions { MetadataSnapshotDirectory = Environment.GetEnvironmentVariable("HUTAO_METADATA_TEST_SNAPSHOT") };
        var service = new MetadataRefreshService(NullLogger<MetadataRefreshService>.Instance, app, database, options);
        try
        {
            await database.Database.MigrateAsync();
            await service.RefreshAllAsync();
            Assert.Equal(15, await database.Avatars.Select(x => x.Locale).Distinct().CountAsync());
            Assert.True(await database.KnownItems.AnyAsync());
            Assert.True(await database.GachaEvents.AnyAsync());
            await GlobalWishStatisticsTests.AssertScheduledRefreshAsync(database);
            Assert.Empty(database.ChangeTracker.Entries());
            int writes = 0;
            database.SavedChanges += (_, e) => writes += e.EntitiesSavedCount;
            await service.RefreshAllAsync();
            Assert.Equal(0, writes);
            Assert.Empty(database.ChangeTracker.Entries());
        }
        finally
        {
            await database.Database.EnsureDeletedAsync();
        }
    }
}
