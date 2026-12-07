using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Azure.Data.Tables;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Logging;
using ShoppingList.Api.Storage;

namespace ShoppingList.Api.Application;

/// <summary>
/// Logical backup of all tables into the private "backups" blob container:
/// backups/{yyyyMMdd-HHmmss}/{Table}.jsonl.gz (one type-preserving JSON object per entity) + manifest.json.
/// Restore upserts entities back (idempotent). Point-in-time consistency across tables is NOT guaranteed
/// (Table Storage has no snapshots); the data model tolerates this because indexes are repairable.
/// </summary>
public sealed class BackupService(TableStore store, TimeProvider clock, ILogger<BackupService> logger)
{
    private BlobContainerClient Container => store.Blobs.GetBlobContainerClient(Tables.BackupContainer);

    public async Task<string> BackupAsync(CancellationToken ct, int keep = 8)
    {
        await Container.CreateIfNotExistsAsync(cancellationToken: ct);
        var name = clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd-HHmmss");
        var counts = new Dictionary<string, int>();
        foreach (var table in Tables.All)
        {
            using var buffer = new MemoryStream();
            var count = 0;
            await using (var gz = new GZipStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
            await using (var writer = new StreamWriter(gz, new UTF8Encoding(false)))
            {
                await foreach (var e in store[table].QueryAsync<TableEntity>(cancellationToken: ct))
                {
                    await writer.WriteLineAsync(Serialize(e));
                    count++;
                }
            }
            buffer.Position = 0;
            await Container.GetBlobClient($"{name}/{table}.jsonl.gz").UploadAsync(buffer, overwrite: true, ct);
            counts[table] = count;
        }
        var manifest = JsonSerializer.Serialize(new { createdAt = clock.GetUtcNow(), schemaVersion = 1, tables = counts });
        await Container.GetBlobClient($"{name}/manifest.json").UploadAsync(BinaryData.FromString(manifest), overwrite: true, ct);
        logger.LogInformation("Backup {Name} created ({Entities} entities)", name, counts.Values.Sum());
        await PruneAsync(keep, ct);
        return name;
    }

    public async Task<List<string>> ListAsync(CancellationToken ct)
    {
        var names = new List<string>();
        await foreach (var b in Container.GetBlobsAsync(Azure.Storage.Blobs.Models.BlobTraits.None, Azure.Storage.Blobs.Models.BlobStates.None, null, ct))
            if (b.Name.EndsWith("/manifest.json", StringComparison.Ordinal)) names.Add(b.Name[..b.Name.IndexOf('/')]);
        return [.. names.OrderDescending()];
    }

    private async Task PruneAsync(int keep, CancellationToken ct)
    {
        foreach (var old in (await ListAsync(ct)).Skip(keep))
            await foreach (var b in Container.GetBlobsAsync(Azure.Storage.Blobs.Models.BlobTraits.None, Azure.Storage.Blobs.Models.BlobStates.None, old + "/", ct))
                await Container.DeleteBlobIfExistsAsync(b.Name, cancellationToken: ct);
    }

    /// <summary>Restores a backup by upserting every entity (existing rows with the same keys are replaced).</summary>
    public async Task<int> RestoreAsync(string name, CancellationToken ct, IReadOnlyCollection<string>? onlyTables = null)
    {
        if (string.IsNullOrEmpty(name) || name.Contains('/') || name.Contains("..")) throw new ArgumentException("Invalid backup name.");
        await store.EnsureCreatedAsync(ct);
        var total = 0;
        foreach (var table in Tables.All.Where(t => onlyTables is null || onlyTables.Contains(t)))
        {
            var blob = Container.GetBlobClient($"{name}/{table}.jsonl.gz");
            if (!await blob.ExistsAsync(ct)) continue;
            await using var stream = await blob.OpenReadAsync(cancellationToken: ct);
            await using var gz = new GZipStream(stream, CompressionMode.Decompress);
            using var reader = new StreamReader(gz, Encoding.UTF8);
            var batch = new List<TableEntity>();
            while (await reader.ReadLineAsync(ct) is { } line)
            {
                if (line.Length == 0) continue;
                var e = Deserialize(line);
                if (table == Tables.ShoppingLists && e.RowKey == Keys.Meta) ForceFullResync(e);
                if (batch.Count > 0 && (batch[0].PartitionKey != e.PartitionKey || batch.Count == 100))
                {
                    await FlushAsync(store[table], batch, ct);
                    batch.Clear();
                }
                batch.Add(e);
                total++;
            }
            if (batch.Count > 0) await FlushAsync(store[table], batch, ct);
        }
        logger.LogInformation("Restored backup {Name} ({Entities} entities)", name, total);
        return total;
    }

    /// <summary>
    /// Restored lists jump far ahead in version and purge watermark, so every client (whatever version it
    /// last saw, before or after the backup) receives a full snapshot instead of a misleading delta.
    /// </summary>
    private static void ForceFullResync(TableEntity meta)
    {
        var v = (meta.GetInt64("Version") ?? 0) + RestoreVersionJump;
        meta["Version"] = v;
        meta["PurgedThroughVersion"] = v;
    }

    public const long RestoreVersionJump = 1_000_000;

    private static Task FlushAsync(TableClient table, List<TableEntity> batch, CancellationToken ct) =>
        table.SubmitTransactionAsync(batch.Select(e => new TableTransactionAction(TableTransactionActionType.UpsertReplace, e)).ToList(), ct);

    // Type-preserving serialization: { "pk", "rk", "p": { name: [type, value] } }
    public static string Serialize(TableEntity e)
    {
        var props = new Dictionary<string, object?[]>();
        foreach (var (k, v) in e)
        {
            if (k is "PartitionKey" or "RowKey" or "Timestamp" or "odata.etag") continue;
            props[k] = v switch
            {
                null => ["null", null],
                string s => ["s", s],
                int i => ["i", i],
                long l => ["l", l.ToString(System.Globalization.CultureInfo.InvariantCulture)],
                double d => ["d", d],
                bool b => ["b", b],
                DateTimeOffset dto => ["t", dto.ToString("O")],
                DateTime dt => ["t", new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc)).ToString("O")],
                Guid g => ["g", g.ToString()],
                byte[] bytes => ["x", Convert.ToBase64String(bytes)],
                BinaryData bd => ["x", Convert.ToBase64String(bd.ToArray())],
                _ => ["s", v.ToString()],
            };
        }
        return JsonSerializer.Serialize(new Dictionary<string, object> { ["pk"] = e.PartitionKey, ["rk"] = e.RowKey, ["p"] = props });
    }

    public static TableEntity Deserialize(string line)
    {
        using var doc = JsonDocument.Parse(line);
        var root = doc.RootElement;
        var e = new TableEntity(root.GetProperty("pk").GetString(), root.GetProperty("rk").GetString());
        foreach (var prop in root.GetProperty("p").EnumerateObject())
        {
            var type = prop.Value[0].GetString();
            var val = prop.Value[1];
            e[prop.Name] = type switch
            {
                "null" => null,
                "s" => val.GetString(),
                "i" => val.GetInt32(),
                "l" => long.Parse(val.GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                "d" => val.GetDouble(),
                "b" => val.GetBoolean(),
                "t" => DateTimeOffset.Parse(val.GetString()!, System.Globalization.CultureInfo.InvariantCulture),
                "g" => Guid.Parse(val.GetString()!),
                "x" => Convert.FromBase64String(val.GetString()!),
                _ => val.ToString(),
            };
        }
        return e;
    }
}
