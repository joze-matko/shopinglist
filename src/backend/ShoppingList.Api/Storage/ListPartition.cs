using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

/// <summary>
/// ShoppingLists table, PK = ListId. One partition holds everything that must change atomically:
///   META            list metadata + monotonically increasing Version (the partition's optimistic lock)
///   ITEM:{itemId}   items (incl. tombstones: IsDeleted = true, kept for the retention period)
///   MEMBER:{userId} authoritative direct membership
///   NOTIFY          bounded notification outbox (one row, aggregated)
///   OP:{opId}       idempotency records (bounded by retention, cleaned opportunistically)
/// Every mutation updates META with its ETag inside the same entity group transaction, so concurrent
/// writers are serialized per list without unconditional overwrites.
/// </summary>
public sealed class ListMeta
{
    public string ListId { get; set; } = "";
    public string? HouseholdId { get; set; }
    public string OwnerId { get; set; } = "";
    public string Name { get; set; } = "";
    public string Colour { get; set; } = "#16a34a";
    public string Icon { get; set; } = "shopping-cart";
    public string Currency { get; set; } = "EUR";
    public long Version { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public bool IsArchived { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    /// <summary>Highest version of tombstones already purged. Clients older than this need a full resync.</summary>
    public long PurgedThroughVersion { get; set; }
    public DateTimeOffset? LastCleanupAt { get; set; }
    public int SchemaVersion { get; set; } = 1;
    public ETag ETag { get; set; }

    public TableEntity ToTable()
    {
        var e = new TableEntity(ListId, Keys.Meta)
        {
            ["Kind"] = "meta", ["ListId"] = ListId, ["HouseholdId"] = HouseholdId, ["OwnerId"] = OwnerId, ["Name"] = Name,
            ["Colour"] = Colour, ["Icon"] = Icon, ["Currency"] = Currency, ["Version"] = Version, ["CreatedAt"] = CreatedAt,
            ["UpdatedAt"] = UpdatedAt, ["IsArchived"] = IsArchived, ["IsDeleted"] = IsDeleted, ["DeletedAt"] = DeletedAt,
            ["PurgedThroughVersion"] = PurgedThroughVersion, ["LastCleanupAt"] = LastCleanupAt, ["SchemaVersion"] = SchemaVersion,
        };
        e.ETag = ETag;
        return e;
    }

    public static ListMeta From(TableEntity e) => new()
    {
        ListId = e.PartitionKey,
        HouseholdId = e.GetString("HouseholdId"),
        OwnerId = e.GetString("OwnerId") ?? "",
        Name = e.GetString("Name") ?? "",
        Colour = e.GetString("Colour") ?? "#16a34a",
        Icon = e.GetString("Icon") ?? "shopping-cart",
        Currency = e.GetString("Currency") ?? "EUR",
        Version = e.GetInt64("Version") ?? 0,
        CreatedAt = e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue,
        UpdatedAt = e.GetDateTimeOffset("UpdatedAt") ?? DateTimeOffset.MinValue,
        IsArchived = e.GetBoolean("IsArchived") ?? false,
        IsDeleted = e.GetBoolean("IsDeleted") ?? false,
        DeletedAt = e.GetDateTimeOffset("DeletedAt"),
        PurgedThroughVersion = e.GetInt64("PurgedThroughVersion") ?? 0,
        LastCleanupAt = e.GetDateTimeOffset("LastCleanupAt"),
        SchemaVersion = e.GetInt32("SchemaVersion") ?? 1,
        ETag = e.ETag,
    };
}

public sealed class ListItem
{
    public string ItemId { get; set; } = "";
    public string Name { get; set; } = "";
    public string NormalizedName { get; set; } = "";
    /// <summary>Quantity in thousandths (decimal-safe integer representation).</summary>
    public long QuantityMilli { get; set; } = 1000;
    public string Unit { get; set; } = "pcs";
    public string CategoryId { get; set; } = "other";
    public string Note { get; set; } = "";
    public int Priority { get; set; }
    /// <summary>Integer minor units of the list currency.</summary>
    public long? EstimatedPriceMinor { get; set; }
    public bool IsPurchased { get; set; }
    public string CreatedBy { get; set; } = "";
    public string? PurchasedBy { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? PurchasedAt { get; set; }
    public long Version { get; set; }
    public bool IsDeleted { get; set; }
    public DateTimeOffset? DeletedAt { get; set; }
    public long SortOrder { get; set; }

    public TableEntity ToTable(string listId) => new(listId, Keys.Item(ItemId))
    {
        ["Kind"] = "item", ["ItemId"] = ItemId, ["Name"] = Name, ["NormalizedName"] = NormalizedName, ["QuantityMilli"] = QuantityMilli,
        ["Unit"] = Unit, ["CategoryId"] = CategoryId, ["Note"] = Note, ["Priority"] = Priority, ["EstimatedPriceMinor"] = EstimatedPriceMinor,
        ["IsPurchased"] = IsPurchased, ["CreatedBy"] = CreatedBy, ["PurchasedBy"] = PurchasedBy, ["CreatedAt"] = CreatedAt,
        ["UpdatedAt"] = UpdatedAt, ["PurchasedAt"] = PurchasedAt, ["Version"] = Version, ["IsDeleted"] = IsDeleted,
        ["DeletedAt"] = DeletedAt, ["SortOrder"] = SortOrder, ["SchemaVersion"] = 1,
    };

    public static ListItem From(TableEntity e) => new()
    {
        ItemId = e.GetString("ItemId") ?? e.RowKey[Keys.ItemPrefix.Length..],
        Name = e.GetString("Name") ?? "",
        NormalizedName = e.GetString("NormalizedName") ?? "",
        QuantityMilli = e.GetInt64("QuantityMilli") ?? 1000,
        Unit = e.GetString("Unit") ?? "pcs",
        CategoryId = e.GetString("CategoryId") ?? "other",
        Note = e.GetString("Note") ?? "",
        Priority = e.GetInt32("Priority") ?? 0,
        EstimatedPriceMinor = e.GetInt64("EstimatedPriceMinor"),
        IsPurchased = e.GetBoolean("IsPurchased") ?? false,
        CreatedBy = e.GetString("CreatedBy") ?? "",
        PurchasedBy = e.GetString("PurchasedBy"),
        CreatedAt = e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue,
        UpdatedAt = e.GetDateTimeOffset("UpdatedAt") ?? DateTimeOffset.MinValue,
        PurchasedAt = e.GetDateTimeOffset("PurchasedAt"),
        Version = e.GetInt64("Version") ?? 0,
        IsDeleted = e.GetBoolean("IsDeleted") ?? false,
        DeletedAt = e.GetDateTimeOffset("DeletedAt"),
        SortOrder = e.GetInt64("SortOrder") ?? 0,
    };
}

public sealed class ListMember
{
    public string UserId { get; set; } = "";
    /// <summary>owner | editor | viewer</summary>
    public string Role { get; set; } = "editor";
    public string DisplayName { get; set; } = "";
    public DateTimeOffset JoinedAt { get; set; }
    public string? InvitedBy { get; set; }
    public long Version { get; set; }

    public TableEntity ToTable(string listId) => new(listId, Keys.Member(UserId))
    {
        ["Kind"] = "member", ["UserId"] = UserId, ["Role"] = Role, ["DisplayName"] = DisplayName, ["JoinedAt"] = JoinedAt,
        ["InvitedBy"] = InvitedBy, ["Version"] = Version, ["SchemaVersion"] = 1,
    };

    public static ListMember From(TableEntity e) => new()
    {
        UserId = e.GetString("UserId") ?? e.RowKey[Keys.MemberPrefix.Length..],
        Role = e.GetString("Role") ?? "viewer",
        DisplayName = e.GetString("DisplayName") ?? "",
        JoinedAt = e.GetDateTimeOffset("JoinedAt") ?? DateTimeOffset.MinValue,
        InvitedBy = e.GetString("InvitedBy"),
        Version = e.GetInt64("Version") ?? 0,
    };
}

/// <summary>Aggregated notification outbox: one row per list, written atomically with the change it describes.</summary>
public sealed class NotifyOutbox
{
    public DateTimeOffset PendingSince { get; set; }
    public DateTimeOffset? LastEnqueuedAt { get; set; }
    /// <summary>{ actorUserId: { added, changed, trips } } — bounded to 20 actors.</summary>
    public Dictionary<string, NotifyCounts> Counts { get; set; } = [];
    public ETag ETag { get; set; }

    public TableEntity ToTable(string listId)
    {
        var e = new TableEntity(listId, Keys.Notify)
        {
            ["Kind"] = "notify", ["PendingSince"] = PendingSince, ["LastEnqueuedAt"] = LastEnqueuedAt,
            ["CountsJson"] = Infrastructure.Json.Serialize(Counts),
        };
        e.ETag = ETag;
        return e;
    }

    public static NotifyOutbox From(TableEntity e) => new()
    {
        PendingSince = e.GetDateTimeOffset("PendingSince") ?? DateTimeOffset.MinValue,
        LastEnqueuedAt = e.GetDateTimeOffset("LastEnqueuedAt"),
        Counts = Infrastructure.Json.Deserialize<Dictionary<string, NotifyCounts>>(e.GetString("CountsJson") ?? "{}") ?? [],
        ETag = e.ETag,
    };
}

public sealed class NotifyCounts
{
    public int Added { get; set; }
    public int Changed { get; set; }
    public int Trips { get; set; }
}

/// <summary>Idempotency record: the final outcome of an operation, returned again for retries.</summary>
public sealed record OpRecord(string OpId, string Status, string? Code, long Version, DateTimeOffset CreatedAt)
{
    public TableEntity ToTable(string listId, string userId) => new(listId, Keys.Op(OpId))
    {
        ["Kind"] = "op", ["Status"] = Status, ["Code"] = Code, ["Version"] = Version, ["CreatedAt"] = CreatedAt, ["UserId"] = userId,
    };

    public static OpRecord From(TableEntity e) => new(
        e.RowKey[Keys.OpPrefix.Length..], e.GetString("Status") ?? "applied", e.GetString("Code"), e.GetInt64("Version") ?? 0,
        e.GetDateTimeOffset("CreatedAt") ?? DateTimeOffset.MinValue);
}

/// <summary>In-memory view of a list partition (excluding OP records).</summary>
public sealed class ListPartition
{
    public ListMeta? Meta { get; set; }
    public Dictionary<string, ListItem> Items { get; } = [];
    public Dictionary<string, ListMember> Members { get; } = [];
    public NotifyOutbox? Notify { get; set; }
}
