// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Microsoft.EntityFrameworkCore.Metadata;
using Snap.Hutao.Extended.Server.Model.Context;

namespace Snap.Hutao.Extended.Server.Service.Metadata;

internal static class MetadataTableUpdater
{
    internal static async Task<int> ApplyAsync<TEntity, TKey>(
        MetadataDbContext database,
        IQueryable<TEntity> scope,
        List<TEntity> incoming,
        Func<TEntity, TKey> key,
        CancellationToken cancellationToken)
        where TEntity : class
        where TKey : notnull
    {
        if (incoming.Count == 0)
        {
            throw new InvalidDataException($"Refusing to clear {typeof(TEntity).Name} from an empty snapshot.");
        }

        // Validate unique keys before scheduling any deletion. The caller scopes keys by locale.
        Dictionary<TKey, TEntity> pending = incoming.ToDictionary(key);
        IProperty[] columns = database.Model.FindEntityType(typeof(TEntity))!.GetProperties().Where(p => !p.IsPrimaryKey()).ToArray();
        try
        {
            List<TEntity> rows = await scope.AsTracking().ToListAsync(cancellationToken).ConfigureAwait(false);
            foreach (TEntity row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!pending.Remove(key(row), out TEntity? replacement))
                {
                    database.Remove(row);
                    continue;
                }

                var current = database.Entry(row).CurrentValues;
                foreach (IProperty column in columns)
                {
                    object? value = column.PropertyInfo!.GetValue(replacement);
                    object? previous = current[column];
                    if (Equals(previous, value))
                    {
                        continue;
                    }

                    // MySQL normalizes JSON whitespace and object key order on write.
                    if (previous is string left && value is string right && column.GetColumnType() == "json" &&
                        JsonElement.DeepEquals(JsonElement.Parse(left), JsonElement.Parse(right)))
                    {
                        continue;
                    }

                    current[column] = value;
                }
            }

            database.AddRange(pending.Values);
            return await database.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            database.ChangeTracker.Clear();
        }
    }
}
