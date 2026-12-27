// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using LibGit2Sharp;
using Snap.Hutao.Extended.Server.Extension;
using Snap.Hutao.Extended.Server.Model.Context;
using Snap.Hutao.Extended.Server.Model.Entity;
using Snap.Hutao.Extended.Server.Model.Metadata;
using Snap.Hutao.Extended.Server.Option;
using Snap.Hutao.Extended.Server.Service.Metadata.Model;
using System.Data.Common;

namespace Snap.Hutao.Extended.Server.Service.Metadata;

public sealed class MetadataRefreshService
{
    private static readonly string[] Locales =
    [
        "CHS", "CHT", "EN", "JP", "KR", "DE", "FR", "ES", "PT", "RU", "TH", "VI", "ID", "IT", "TR",
    ];

    private readonly ILogger<MetadataRefreshService> logger;
    private readonly AppDbContext appDbContext;
    private readonly MetadataDbContext metadataDbContext;
    private readonly string repoDirectory;
    private readonly bool usesSnapshot;
    private int changes;

    public MetadataRefreshService(
        ILogger<MetadataRefreshService> logger,
        AppDbContext appDbContext,
        MetadataDbContext metadataDbContext, AppOptions options)
    {
        this.logger = logger;
        this.appDbContext = appDbContext;
        this.metadataDbContext = metadataDbContext;
        usesSnapshot = !string.IsNullOrWhiteSpace(options.MetadataSnapshotDirectory);
        repoDirectory = usesSnapshot ? options.MetadataSnapshotDirectory! : "Snap.Metadata";
    }

    public async Task RefreshAllAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        await EnsureGitRepo(cancellationToken).ConfigureAwait(false);
        int? previousTimeout = metadataDbContext.Database.GetCommandTimeout();
        var failures = new List<Exception>();
        int total = 0;
        Stopwatch timer = Stopwatch.StartNew();
        try
        {
            if (previousTimeout is null or (> 0 and < 120))
            {
                metadataDbContext.Database.SetCommandTimeout(120);
            }

            foreach (string locale in Locales)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    int count = await RefreshLocaleAsync(locale, cancellationToken).ConfigureAwait(false);
                    total += count;
                    logger.LogInformation("[{Locale}] 元数据刷新完成，变更 {Count} 行", locale, count);
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !cancellationToken.IsCancellationRequested)
                {
                    failures.Add(ex);
                    logger.LogError(ex, "[{Locale}] 元数据刷新失败，保留上次提交的版本", locale);
                }
            }

            if (failures.Count != 0)
            {
                throw new AggregateException($"Metadata refresh failed for {failures.Count} locale(s).", failures);
            }

            logger.LogInformation("元数据刷新完成，{Locales} 种语言，变更 {Count} 行，耗时 {Seconds:F2} 秒", Locales.Length, total, timer.Elapsed.TotalSeconds);
        }
        finally
        {
            metadataDbContext.Database.SetCommandTimeout(previousTimeout);
        }
    }

    private static bool IsTransient(Exception exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is TimeoutException or DbException { IsTransient: true })
            {
                return true;
            }
        }

        return false;
    }

    private async Task<int> RefreshLocaleAsync(string locale, CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                changes = 0;

                // Commit the locale and its derived data together. Disposal rolls back failed writes.
                using var transaction = await metadataDbContext.Database.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
                await RefreshByLocaleAsync(locale, cancellationToken).ConfigureAwait(false);
                if (locale == "CHS")
                {
                    await RefreshKnownItemsAsync(cancellationToken).ConfigureAwait(false);
                }

                await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
                return changes;
            }
            catch (Exception ex) when (attempt < 3 && !cancellationToken.IsCancellationRequested && IsTransient(ex))
            {
                logger.LogWarning("[{Locale}] 元数据刷新暂时失败，准备第 {Attempt} 次重试", locale, attempt);
                await Task.Delay(TimeSpan.FromSeconds(attempt), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                metadataDbContext.ChangeTracker.Clear();
            }
        }
    }

    private async Task RefreshByLocaleAsync(string locale, CancellationToken cancellationToken)
    {
        string localePath = Path.Combine(repoDirectory, "Genshin", locale);
        string manifest = await File.ReadAllTextAsync(Path.Combine(localePath, "Meta.json"), cancellationToken).ConfigureAwait(false);
        var entries = JsonSerializer.Deserialize<Dictionary<string, string>>(manifest)
            ?? throw new InvalidDataException("Missing metadata manifest.");

        var expectedAvatars = entries.Keys.Where(key => key.StartsWith("Avatar/", StringComparison.Ordinal)).ToHashSet(StringComparer.Ordinal);
        string[] avatarFiles = Directory.GetFiles(Path.Combine(localePath, "Avatar"), "*.json");
        if (expectedAvatars.Count == 0 || !expectedAvatars.SetEquals(avatarFiles.Select(file => "Avatar/" + Path.GetFileNameWithoutExtension(file))))
        {
            throw new InvalidDataException("The avatar directory does not match Meta.json.");
        }

        await RefreshTableAsync(locale, localePath, "Achievement.json",
            metadataDbContext.Achievements.Where(a => a.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Achievement>>(json);
                return items?.Select(a => new MetadataAchievement
                {
                    Id = a.Id,
                    Locale = loc,
                    Goal = a.Goal,
                    Order = a.Order,
                    Title = a.Title,
                    Description = a.Description,
                    Progress = a.Progress,
                    Version = a.Version,
                    IsDailyQuest = a.IsDailyQuest,
                    PreviousId = a.PreviousId,
                    FinishReward = a.FinishReward.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "AchievementGoal.json",
            metadataDbContext.AchievementGoals.Where(a => a.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<AchievementGoal>>(json);
                return items?.Select(a => new MetadataAchievementGoal
                {
                    Id = a.Id,
                    Locale = loc,
                    Order = a.Order,
                    Name = a.Name,
                    Icon = a.Icon,
                    FinishReward = a.FinishReward.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "BeyondItem.json",
            metadataDbContext.BeyondItems.Where(b => b.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<BeyondItem>>(json);
                return items?.Select(b => new MetadataBeyondItem
                {
                    Id = b.Id,
                    Locale = loc,
                    Name = b.Name,
                    Description = b.Description,
                    Type = b.Type,
                    RankLevel = b.RankLevel,
                    Icon = b.Icon,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Chapter.json",
            metadataDbContext.Chapters.Where(c => c.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Chapter>>(json);
                return items?.Select(c => new MetadataChapter
                {
                    Id = c.Id,
                    Locale = loc,
                    GroupId = c.GroupId,
                    Number = string.IsNullOrEmpty(c.Number) ? null : c.Number,
                    Title = string.IsNullOrEmpty(c.Title) ? null : c.Title,
                    ImageTitle = string.IsNullOrEmpty(c.ImageTitle) ? null : c.ImageTitle,
                    CityId = c.CityId,
                    ChapterIcon = string.IsNullOrEmpty(c.ChapterIcon) ? null : c.ChapterIcon,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "DisplayItem.json",
            metadataDbContext.DisplayItems.Where(d => d.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<DisplayItem>>(json);
                return items?.Select(d => new MetadataDisplayItem
                {
                    Id = d.Id,
                    Locale = loc,
                    Name = d.Name,
                    Description = d.Description,
                    TypeDescription = d.TypeDescription,
                    RankLevel = d.RankLevel,
                    ItemType = d.ItemType,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Furniture.json",
            metadataDbContext.Furniture.Where(f => f.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Furniture>>(json);
                return items?.Select(f => new MetadataFurniture
                {
                    Id = f.Id,
                    Locale = loc,
                    Name = f.Name,
                    Description = f.Description,
                    Comfort = f.Comfort,
                    Cost = f.Cost,
                    RankLevel = f.RankLevel,
                    Types = f.Types?.GetRawText(),
                    SourceTexts = f.SourceTexts?.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "FurnitureMake.json",
            metadataDbContext.FurnitureMakes.Where(f => f.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<FurnitureMake>>(json);
                return items?.Select(f => new MetadataFurnitureMake
                {
                    Id = f.Id,
                    Locale = loc,
                    ItemId = f.ItemId,
                    Experience = f.Experience,
                    Materials = f.Materials.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "FurnitureSuite.json",
            metadataDbContext.FurnitureSuites.Where(f => f.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<FurnitureSuite>>(json);
                return items?.Select(f => new MetadataFurnitureSuite
                {
                    Id = f.Id,
                    Locale = loc,
                    Name = f.Name,
                    Description = f.Description,
                    Types = f.Types?.GetRawText(),
                    Units = f.Units?.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "FurnitureType.json",
            metadataDbContext.FurnitureTypes.Where(f => f.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<FurnitureType>>(json);
                return items?.Select(f => new MetadataFurnitureType
                {
                    Id = f.Id,
                    Locale = loc,
                    Category = f.Category,
                    Name = f.Name,
                    Name2 = f.Name2,
                    TabIcon = f.TabIcon,
                    Sort = f.Sort,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "HyperLinkName.json",
            metadataDbContext.HyperLinkNames.Where(h => h.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<HyperLinkName>>(json);
                return items?.Select(h => new MetadataHyperLinkName
                {
                    Id = h.Id,
                    Locale = loc,
                    Name = h.Name,
                    Description = h.Description,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Material.json",
            metadataDbContext.Materials.Where(m => m.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Material>>(json);
                return items?.Select(m => new MetadataMaterial
                {
                    Id = m.Id,
                    Locale = loc,
                    Name = m.Name,
                    Description = m.Description,
                    TypeDescription = m.TypeDescription,
                    RankLevel = m.RankLevel,
                    ItemType = m.ItemType,
                    MaterialType = m.MaterialType,
                    Icon = m.Icon,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Monster.json",
            metadataDbContext.Monsters.Where(m => m.Locale == locale), static row => row.DescribeId, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Monster>>(json);
                return items?.Select(m => new MetadataMonster
                {
                    Id = m.Id,
                    Locale = loc,
                    DescribeId = m.DescribeId,
                    Name = m.Name,
                    Title = m.Title,
                    Icon = m.Icon,
                    Type = m.Type,
                    Arkhe = m.Arkhe,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "NameCard.json",
            metadataDbContext.NameCards.Where(n => n.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<NameCard>>(json);
                return items?.Select(n => new MetadataNameCard
                {
                    Id = n.Id,
                    Locale = loc,
                    Name = n.Name,
                    Description = n.Description,
                    RankLevel = n.RankLevel,
                    Pictures = n.Pictures.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "ProfilePicture.json",
            metadataDbContext.ProfilePictures.Where(p => p.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<ProfilePicture>>(json);
                return items?.Select(p => new MetadataProfilePicture
                {
                    Id = p.Id,
                    Locale = loc,
                    Name = p.Name,
                    Icon = p.Icon,
                    UnlockType = p.UnlockType,
                    UnlockParameter = p.UnlockParameter,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Reliquary.json",
            metadataDbContext.Reliquaries.Where(r => r.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Reliquary>>(json);
                return items?.SelectMany(r =>
                {
                    var ids = r.Ids.Deserialize<uint[]>();
                    return (ids ?? []).Select(id => new MetadataReliquary
                    {
                        Id = id,
                        Locale = loc,
                        SetId = r.SetId,
                        EquipType = r.EquipType,
                        Name = r.Name,
                        Description = r.Description,
                        RankLevel = r.RankLevel,
                        Ids = r.Ids.GetRawText(),
                    });
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "ReliquarySet.json",
            metadataDbContext.ReliquarySets.Where(r => r.Locale == locale), static row => row.SetId, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<ReliquarySet>>(json);
                return items?.Select(r => new MetadataReliquarySet
                {
                    SetId = r.SetId,
                    Locale = loc,
                    Name = r.Name,
                    Icon = r.Icon,
                    EquipAffixIds = r.EquipAffixIds.GetRawText(),
                    NeedNumber = r.NeedNumber.GetRawText(),
                    Descriptions = r.Descriptions.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "RoleCombatSchedule.json",
            metadataDbContext.RoleCombatSchedules.Where(r => r.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<RoleCombatSchedule>>(json);
                return items?.Select(r => new MetadataRoleCombatSchedule
                {
                    Id = r.Id,
                    Locale = loc,
                    Begin = DateTime.Parse(r.Begin),
                    End = DateTime.Parse(r.End),
                    Elements = r.Elements.GetRawText(),
                    SpecialAvatars = r.SpecialAvatars.GetRawText(),
                    InitialAvatars = r.InitialAvatars.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "TowerSchedule.json",
            metadataDbContext.TowerSchedules.Where(t => t.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<TowerSchedule>>(json);
                return items?.Select(t => new MetadataTowerSchedule
                {
                    Id = t.Id,
                    Locale = loc,
                    Open = DateTime.Parse(t.Open),
                    Close = DateTime.Parse(t.Close),
                    BuffName = t.BuffName,
                    Icon = t.Icon,
                    FloorIds = t.FloorIds.GetRawText(),
                    Descriptions = t.Descriptions.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Combine.json",
            metadataDbContext.Combines.Where(c => c.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Combine>>(json);
                return items?.Select(c => new MetadataCombine
                {
                    Id = c.Id,
                    Locale = loc,
                    Type = c.Type,
                    SubType = c.SubType,
                    RecipeType = c.RecipeType,
                    Cost = c.Cost,
                    Result = c.Result.GetRawText(),
                    Materials = c.Materials.GetRawText(),
                    EffectDescription = c.EffectDescription,
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "MainQuest.json",
            metadataDbContext.MainQuests.Where(m => m.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<MainQuest>>(json);
                return items?.Select(m => new MetadataMainQuest
                {
                    Id = m.Id,
                    Locale = loc,
                    Type = m.Type,
                    Title = m.Title,
                    Description = m.Description,
                    UnlockDescription = m.UnlockDescription,
                    ChapterId = m.ChapterId,
                    SortWeight = m.SortWeight,
                    RecommendLevel = m.RecommendLevel,
                    ActivityId = m.ActivityId,
                    MainQuestTag = m.MainQuestTag,
                    ShowType = m.ShowType,
                    Repeatable = m.Repeatable,
                    Series = m.Series,
                    TaskId = m.TaskId,
                    RewardList = m.RewardList.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "Weapon.json",
            metadataDbContext.Weapons.Where(w => w.Locale == locale), static row => row.Id, cancellationToken,
            (json, loc) =>
            {
                var items = JsonSerializer.Deserialize<List<Weapon>>(json);
                return items?.Select(w => new MetadataWeapon
                {
                    Id = w.Id,
                    Locale = loc,
                    Name = w.Name,
                    Description = w.Description,
                    RankLevel = w.RankLevel,
                    WeaponType = w.WeaponType,
                    Icon = w.Icon,
                    AwakenIcon = w.AwakenIcon,
                    GrowCurves = w.GrowCurves.GetRawText(),
                    Affix = w.Affix?.GetRawText(),
                    CultivationItems = w.CultivationItems.GetRawText(),
                }).ToList();
            }).ConfigureAwait(false);

        await RefreshTableAsync(locale, localePath, "GachaEvent.json",
            metadataDbContext.GachaEvents.Where(g => g.Locale == locale), static row => (row.Version, row.Name, row.Order), cancellationToken,
            (json, loc) =>
            {
                var events = JsonSerializer.Deserialize<List<GachaEvent>>(json);
                return events?.Select(e => new GachaEventInfo
                {
                    Version = e.Version,
                    Name = e.Name,
                    Locale = loc,
                    Order = (uint)e.Order,
                    From = DateTimeOffset.Parse(e.From, System.Globalization.CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(8)).DateTime,
                    To = DateTimeOffset.Parse(e.To, System.Globalization.CultureInfo.InvariantCulture).ToOffset(TimeSpan.FromHours(8)).DateTime,
                    UpOrangeList = e.UpOrangeList.GetRawText(),
                    Type = (GachaConfigType)e.Type,
                }).ToList();
            }).ConfigureAwait(false);

        var avatars = new List<MetadataAvatar>();
        foreach (string file in avatarFiles)
        {
            string json = await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false);
            var avatar = JsonSerializer.Deserialize<Avatar>(json);
            if (avatar is null || avatar.Id.ToString() != Path.GetFileNameWithoutExtension(file))
            {
                throw new InvalidDataException($"Invalid avatar file: {Path.GetFileName(file)}");
            }

            avatars.Add(new MetadataAvatar
            {
                Id = avatar.Id,
                Locale = locale,
                Name = avatar.Name,
                Description = avatar.Description,
                Quality = avatar.Quality,
                Weapon = avatar.Weapon,
                Icon = avatar.Icon,
                SideIcon = avatar.SideIcon,
                Sort = avatar.Sort,
                Body = avatar.Body,
                BaseValue = avatar.BaseValue.GetRawText(),
                GrowCurves = avatar.GrowCurves.GetRawText(),
                SkillDepot = avatar.SkillDepot.GetRawText(),
                FetterInfo = avatar.FetterInfo?.GetRawText(),
                Costumes = avatar.Costumes?.GetRawText(),
            });
        }

        changes += await MetadataTableUpdater.ApplyAsync(metadataDbContext, metadataDbContext.Avatars.Where(a => a.Locale == locale),
            avatars, static row => row.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task RefreshTableAsync<TEntity, TKey>(
        string locale,
        string localePath,
        string fileName,
        IQueryable<TEntity> query,
        Func<TEntity, TKey> key,
        CancellationToken cancellationToken,
        Func<string, string, List<TEntity>?> converter)
        where TEntity : class
        where TKey : notnull
    {
        string json = await File.ReadAllTextAsync(Path.Combine(localePath, fileName), cancellationToken).ConfigureAwait(false);
        var entities = converter(json, locale) ?? throw new InvalidDataException($"Invalid metadata: {fileName}");
        changes += await MetadataTableUpdater.ApplyAsync(metadataDbContext, query, entities, key, cancellationToken).ConfigureAwait(false);
    }

    private async Task RefreshKnownItemsAsync(CancellationToken cancellationToken)
    {
        // Read back the validated CHS data in the same transaction, preserving the original precedence.
        var items = await metadataDbContext.Materials.Where(x => x.Locale == "CHS")
            .Select(x => new KnownItem { Id = x.Id, Quality = x.RankLevel }).ToListAsync(cancellationToken).ConfigureAwait(false);
        items.AddRange(await metadataDbContext.DisplayItems.Where(x => x.Locale == "CHS")
            .Select(x => new KnownItem { Id = x.Id, Quality = x.RankLevel }).ToListAsync(cancellationToken).ConfigureAwait(false));
        items.AddRange(await metadataDbContext.Weapons.Where(x => x.Locale == "CHS")
            .Select(x => new KnownItem { Id = x.Id, Quality = x.RankLevel }).ToListAsync(cancellationToken).ConfigureAwait(false));
        items.AddRange(await metadataDbContext.Avatars.Where(x => x.Locale == "CHS")
            .Select(x => new KnownItem { Id = x.Id, Quality = x.Quality }).ToListAsync(cancellationToken).ConfigureAwait(false));
        changes += await MetadataTableUpdater.ApplyAsync(metadataDbContext, metadataDbContext.KnownItems,
            items.DistinctBy(x => x.Id).ToList(), static row => row.Id, cancellationToken).ConfigureAwait(false);
    }

    private async Task EnsureGitRepo(CancellationToken cancellationToken = default)
    {
        if (usesSnapshot)
        {
            if (!Directory.Exists(Path.Combine(repoDirectory, "Genshin")))
            {
                throw new DirectoryNotFoundException("The metadata snapshot has no Genshin directory.");
            }

            return;
        }

        GitRepository? gitRepo = await appDbContext.GitRepositories
            .FirstOrDefaultAsync(r => r.Name == "Snap.Metadata", cancellationToken)
            .ConfigureAwait(false);

        string directory = repoDirectory;

        if (gitRepo == null)
        {
            throw new InvalidOperationException("Missing Snap.Metadata repository configuration.");
        }

        FetchOptions fetchOptions = new()
        {
            Depth = 1,
            Prune = true,
            TagFetchMode = TagFetchMode.None,
            ProxyOptions = { ProxyType = ProxyType.Auto },
        };

        if (!Repository.IsValid(directory))
        {
            if (Directory.Exists(directory))
            {
                Directory.Delete(directory, true);
            }

            Repository.AdvancedClone(gitRepo.HttpsUrl, directory, new(fetchOptions)
            {
                Checkout = true,
            });
        }
        else
        {
            using Repository repo = new(directory);
            Configuration config = repo.Config;
            config.Set("core.longpaths", true);
            config.Set("safe.directory", true);
            if (string.IsNullOrEmpty(fetchOptions.ProxyOptions.Url))
            {
                config.Unset("http.proxy");
                config.Unset("https.proxy");
            }
            else
            {
                config.Set("http.proxy", fetchOptions.ProxyOptions.Url);
                config.Set("https.proxy", fetchOptions.ProxyOptions.Url);
            }

            repo.Network.Remotes.Update("origin", remote => remote.Url = gitRepo.HttpsUrl);
            repo.RemoveUntrackedFiles();
            fetchOptions.UpdateFetchHead = false;
            Commands.Fetch(repo, repo.Head.RemoteName, Array.Empty<string>(), fetchOptions, default);

            File.WriteAllText(Path.Combine(directory, ".git//shallow"), string.Join("", repo.Branches.Where(static branch => branch.IsRemote).Select(static branch => $"{branch.Tip.Sha}\n")));

            Branch remoteBranch = repo.Branches["origin/main"];
            Branch localBranch = repo.Branches["main"] ?? repo.CreateBranch("main", remoteBranch.Tip);
            repo.Branches.Update(localBranch, b => b.TrackedBranch = remoteBranch.CanonicalName);
            repo.Reset(ResetMode.Hard, remoteBranch.Tip);
            repo.RemoveUntrackedFiles();
        }
    }
}
