using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IPasskeyRepository
{
    Task<PasskeyEntity?> GetAsync(string userId, string credentialIdHash, CancellationToken ct);
    Task<List<PasskeyEntity>> ListAsync(string userId, CancellationToken ct);
    /// <summary>Inserts a credential. Returns false when it already exists.</summary>
    Task<bool> TryAddAsync(string userId, PasskeyEntity passkey, CancellationToken ct);
    /// <summary>Conditional update (ETag). Throws <see cref="ConcurrencyException"/> when it changed meanwhile.</summary>
    Task UpdateAsync(PasskeyEntity passkey, CancellationToken ct);
    Task DeleteAsync(string userId, string credentialIdHash, CancellationToken ct);

    Task AddChallengeAsync(WebAuthnChallengeEntity challenge, CancellationToken ct);
    /// <summary>Reads and deletes a challenge in one step; returns null when it does not exist or was already used.</summary>
    Task<WebAuthnChallengeEntity?> TakeChallengeAsync(string challengeId, CancellationToken ct);
    Task<int> PurgeExpiredChallengesAsync(DateTimeOffset now, CancellationToken ct);
}

/// <summary>
/// Passkey credentials live in the owner's Users partition (PK = UserId, RK = "PASSKEY:{hash}"); WebAuthn
/// challenges in the Sessions table's "WEBAUTHN" partition. No new tables and no scans on user paths.
/// </summary>
public sealed class PasskeyRepository(TableStore store) : IPasskeyRepository
{
    private TableClient Users => store[Tables.Users];
    private TableClient Challenges => store[Tables.Sessions];

    public async Task<PasskeyEntity?> GetAsync(string userId, string credentialIdHash, CancellationToken ct)
    {
        var r = await Users.GetEntityIfExistsAsync<PasskeyEntity>(userId, Keys.Passkey(credentialIdHash), cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public async Task<List<PasskeyEntity>> ListAsync(string userId, CancellationToken ct)
    {
        var from = Keys.PasskeyPrefix;
        var to = Keys.PrefixEnd(Keys.PasskeyPrefix);
        var list = new List<PasskeyEntity>();
        await foreach (var p in Users.QueryAsync<PasskeyEntity>(
            $"PartitionKey eq {Keys.Q(userId)} and RowKey ge {Keys.Q(from)} and RowKey lt {Keys.Q(to)}", cancellationToken: ct))
            list.Add(p);
        return list;
    }

    public async Task<bool> TryAddAsync(string userId, PasskeyEntity passkey, CancellationToken ct)
    {
        passkey.PartitionKey = userId;
        try
        {
            await Users.AddEntityAsync(passkey, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;
        }
    }

    public async Task UpdateAsync(PasskeyEntity passkey, CancellationToken ct)
    {
        try
        {
            await Users.UpdateEntityAsync(passkey, passkey.ETag, TableUpdateMode.Replace, ct);
        }
        catch (RequestFailedException ex) when (ex.Status is 412 or 404)
        {
            throw new ConcurrencyException("Passkey changed concurrently.");
        }
    }

    public async Task DeleteAsync(string userId, string credentialIdHash, CancellationToken ct) =>
        await Users.DeleteEntityAsync(userId, Keys.Passkey(credentialIdHash), ETag.All, ct);

    public Task AddChallengeAsync(WebAuthnChallengeEntity challenge, CancellationToken ct)
    {
        challenge.PartitionKey = Keys.WebAuthnChallengePartition;
        return Challenges.AddEntityAsync(challenge, ct);
    }

    public async Task<WebAuthnChallengeEntity?> TakeChallengeAsync(string challengeId, CancellationToken ct)
    {
        var r = await Challenges.GetEntityIfExistsAsync<WebAuthnChallengeEntity>(Keys.WebAuthnChallengePartition, challengeId, cancellationToken: ct);
        if (!r.HasValue) return null;
        try
        {
            // Conditional delete: of two concurrent uses only one succeeds, so a challenge is never used twice.
            await Challenges.DeleteEntityAsync(Keys.WebAuthnChallengePartition, challengeId, r.Value!.ETag, ct);
        }
        catch (RequestFailedException ex) when (ex.Status is 404 or 412)
        {
            return null;
        }
        return r.Value;
    }

    public async Task<int> PurgeExpiredChallengesAsync(DateTimeOffset now, CancellationToken ct)
    {
        var count = 0;
        await foreach (var c in Challenges.QueryAsync<WebAuthnChallengeEntity>(
            x => x.PartitionKey == Keys.WebAuthnChallengePartition && x.ExpiresAt < now, select: ["PartitionKey", "RowKey"], cancellationToken: ct))
        {
            try
            {
                await Challenges.DeleteEntityAsync(c.PartitionKey, c.RowKey, ETag.All, ct);
                count++;
            }
            catch (RequestFailedException ex) when (ex.Status == 404)
            {
                // Used meanwhile.
            }
        }
        return count;
    }
}
