using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IInvitationRepository
{
    Task<InvitationEntity?> GetAsync(string tokenHash, CancellationToken ct);
    /// <summary>Creates the invitation and its index rows (recipient, target).</summary>
    Task CreateAsync(InvitationEntity invitation, CancellationToken ct);
    /// <summary>Conditional update (ETag): guarantees single use under concurrent accepts.</summary>
    Task UpdateAsync(InvitationEntity invitation, CancellationToken ct);
    Task<List<InvitationEntity>> ListByRecipientAsync(string emailHash, CancellationToken ct);
    Task<List<InvitationEntity>> ListByTargetAsync(string targetId, CancellationToken ct);
    Task RemoveIndexesAsync(InvitationEntity invitation, CancellationToken ct);
    Task DeleteAsync(string tokenHash, CancellationToken ct);
}

public sealed class InvitationRepository(TableStore store) : IInvitationRepository
{
    private TableClient Table => store[Tables.Invitations];

    public async Task<InvitationEntity?> GetAsync(string tokenHash, CancellationToken ct)
    {
        var r = await Table.GetEntityIfExistsAsync<InvitationEntity>(tokenHash, Keys.InvitationRow, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public async Task CreateAsync(InvitationEntity inv, CancellationToken ct)
    {
        inv.PartitionKey = inv.TokenHash;
        inv.RowKey = Keys.InvitationRow;
        await Table.AddEntityAsync(inv, ct);
        await Table.UpsertEntityAsync(IndexRow(inv, Keys.InvitationTarget(inv.TargetId)), TableUpdateMode.Replace, ct);
        if (inv.RecipientEmailHash is not null)
            await Table.UpsertEntityAsync(IndexRow(inv, Keys.InvitationRecipient(inv.RecipientEmailHash)), TableUpdateMode.Replace, ct);
    }

    private static InvitationEntity IndexRow(InvitationEntity inv, string pk) => new()
    {
        PartitionKey = pk, RowKey = inv.TokenHash, TokenHash = inv.TokenHash, Kind = inv.Kind, TargetId = inv.TargetId, TargetName = inv.TargetName,
        Role = inv.Role, CreatedBy = inv.CreatedBy, CreatedByName = inv.CreatedByName, CreatedAt = inv.CreatedAt, ExpiresAt = inv.ExpiresAt,
        RecipientEmail = inv.RecipientEmail, Status = inv.Status,
    };

    public async Task UpdateAsync(InvitationEntity inv, CancellationToken ct)
    {
        try
        {
            var r = await Table.UpdateEntityAsync(inv, inv.ETag, TableUpdateMode.Replace, ct);
            inv.ETag = r.Headers.ETag ?? inv.ETag;
        }
        catch (RequestFailedException ex) when (ex.Status is 412 or 404)
        {
            throw new ConcurrencyException("Invitation changed concurrently.");
        }
    }

    private async Task<List<InvitationEntity>> ListPartitionAsync(string pk, CancellationToken ct)
    {
        var list = new List<InvitationEntity>();
        await foreach (var e in Table.QueryAsync<InvitationEntity>(x => x.PartitionKey == pk, cancellationToken: ct)) list.Add(e);
        return list;
    }

    public Task<List<InvitationEntity>> ListByRecipientAsync(string emailHash, CancellationToken ct) => ListPartitionAsync(Keys.InvitationRecipient(emailHash), ct);
    public Task<List<InvitationEntity>> ListByTargetAsync(string targetId, CancellationToken ct) => ListPartitionAsync(Keys.InvitationTarget(targetId), ct);

    public async Task RemoveIndexesAsync(InvitationEntity inv, CancellationToken ct)
    {
        await Table.DeleteEntityAsync(Keys.InvitationTarget(inv.TargetId), inv.TokenHash, ETag.All, ct);
        if (inv.RecipientEmailHash is not null) await Table.DeleteEntityAsync(Keys.InvitationRecipient(inv.RecipientEmailHash), inv.TokenHash, ETag.All, ct);
    }

    public async Task DeleteAsync(string tokenHash, CancellationToken ct) => await Table.DeleteEntityAsync(tokenHash, Keys.InvitationRow, ETag.All, ct);
}
