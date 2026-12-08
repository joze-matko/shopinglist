using Azure;
using Azure.Data.Tables;

namespace ShoppingList.Api.Storage;

public interface IUserRepository
{
    Task<UserEntity?> GetAsync(string userId, CancellationToken ct);
    Task AddAsync(UserEntity user, CancellationToken ct);
    /// <summary>Inserts a new profile and its first passkey in one transaction. Throws <see cref="ConcurrencyException"/> if either exists.</summary>
    Task AddWithPasskeyAsync(UserEntity user, PasskeyEntity passkey, CancellationToken ct);
    /// <summary>Conditional update (ETag). Throws <see cref="ConcurrencyException"/> when the user changed meanwhile.</summary>
    Task UpdateAsync(UserEntity user, CancellationToken ct);
    Task DeleteAsync(string userId, CancellationToken ct);
    /// <summary>Admin listing (paged). Scans the Users table — acceptable for rare admin use only.</summary>
    Task<(List<UserEntity> Items, string? Continuation)> ListAsync(string? continuation, int pageSize, CancellationToken ct);
}

public sealed class UserRepository(TableStore store) : IUserRepository
{
    private TableClient Table => store[Tables.Users];

    public async Task<UserEntity?> GetAsync(string userId, CancellationToken ct)
    {
        var r = await Table.GetEntityIfExistsAsync<UserEntity>(userId, Keys.Profile, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public Task AddAsync(UserEntity user, CancellationToken ct)
    {
        user.PartitionKey = user.UserId;
        user.RowKey = Keys.Profile;
        return Table.AddEntityAsync(user, ct);
    }

    public async Task AddWithPasskeyAsync(UserEntity user, PasskeyEntity passkey, CancellationToken ct)
    {
        user.PartitionKey = user.UserId;
        user.RowKey = Keys.Profile;
        passkey.PartitionKey = user.UserId;
        try
        {
            await Table.SubmitTransactionAsync([new TableTransactionAction(TableTransactionActionType.Add, user), new TableTransactionAction(TableTransactionActionType.Add, passkey)], ct);
        }
        catch (TableTransactionFailedException ex) when (ex.Status == 409)
        {
            throw new ConcurrencyException("User or passkey already exists.");
        }
    }

    public async Task UpdateAsync(UserEntity user, CancellationToken ct)
    {
        try
        {
            await Table.UpdateEntityAsync(user, user.ETag, TableUpdateMode.Replace, ct);
        }
        catch (RequestFailedException ex) when (ex.Status == 412)
        {
            throw new ConcurrencyException("User changed concurrently.");
        }
    }

    public async Task DeleteAsync(string userId, CancellationToken ct) => await Table.DeleteEntityAsync(userId, Keys.Profile, ETag.All, ct);

    public async Task<(List<UserEntity> Items, string? Continuation)> ListAsync(string? continuation, int pageSize, CancellationToken ct)
    {
        await foreach (var page in Table.QueryAsync<UserEntity>($"RowKey eq {Keys.Q(Keys.Profile)}", maxPerPage: pageSize, cancellationToken: ct).AsPages(continuation, pageSize))
            return (page.Values.ToList(), page.ContinuationToken);
        return ([], null);
    }
}

public interface IUserIdentityRepository
{
    Task<IdentityEntity?> FindAsync(string identityKey, CancellationToken ct);
    /// <summary>Inserts a new mapping. Returns false when the key already exists (never overwrites).</summary>
    Task<bool> TryAddAsync(string identityKey, IdentityEntity identity, CancellationToken ct);
    Task UpsertEmailIndexAsync(string email, string userId, CancellationToken ct);
    Task DeleteAsync(string identityKey, CancellationToken ct);
}

public sealed class UserIdentityRepository(TableStore store) : IUserIdentityRepository
{
    private const string Row = "ID";
    private TableClient Table => store[Tables.UserIdentities];

    public async Task<IdentityEntity?> FindAsync(string identityKey, CancellationToken ct)
    {
        var r = await Table.GetEntityIfExistsAsync<IdentityEntity>(identityKey, Row, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public async Task<bool> TryAddAsync(string identityKey, IdentityEntity identity, CancellationToken ct)
    {
        identity.PartitionKey = identityKey;
        identity.RowKey = Row;
        try
        {
            await Table.AddEntityAsync(identity, ct);
            return true;
        }
        catch (RequestFailedException ex) when (ex.Status == 409)
        {
            return false;
        }
    }

    public Task UpsertEmailIndexAsync(string email, string userId, CancellationToken ct) =>
        Table.UpsertEntityAsync(new IdentityEntity { PartitionKey = Keys.EmailIndex(email), RowKey = Row, UserId = userId, Provider = "email", CreatedAt = DateTimeOffset.UtcNow }, TableUpdateMode.Replace, ct);

    public async Task DeleteAsync(string identityKey, CancellationToken ct) => await Table.DeleteEntityAsync(identityKey, Row, ETag.All, ct);
}

public interface ISessionRepository
{
    Task<SessionEntity?> GetAsync(string userId, string sessionId, CancellationToken ct);
    Task AddAsync(SessionEntity session, CancellationToken ct);
    Task UpdateAsync(SessionEntity session, CancellationToken ct);
    Task DeleteAsync(string userId, string sessionId, CancellationToken ct);
    Task<List<SessionEntity>> ListAsync(string userId, CancellationToken ct);
    Task DeleteAllAsync(string userId, CancellationToken ct);
}

public sealed class SessionRepository(TableStore store) : ISessionRepository
{
    private TableClient Table => store[Tables.Sessions];

    public async Task<SessionEntity?> GetAsync(string userId, string sessionId, CancellationToken ct)
    {
        var r = await Table.GetEntityIfExistsAsync<SessionEntity>(userId, sessionId, cancellationToken: ct);
        return r.HasValue ? r.Value : null;
    }

    public Task AddAsync(SessionEntity session, CancellationToken ct) => Table.AddEntityAsync(session, ct);

    public async Task UpdateAsync(SessionEntity session, CancellationToken ct)
    {
        try
        {
            await Table.UpdateEntityAsync(session, session.ETag, TableUpdateMode.Replace, ct);
        }
        catch (RequestFailedException ex) when (ex.Status is 412 or 404)
        {
            throw new ConcurrencyException("Session changed concurrently.");
        }
    }

    public async Task DeleteAsync(string userId, string sessionId, CancellationToken ct) => await Table.DeleteEntityAsync(userId, sessionId, ETag.All, ct);

    public async Task<List<SessionEntity>> ListAsync(string userId, CancellationToken ct)
    {
        var list = new List<SessionEntity>();
        await foreach (var s in Table.QueryAsync<SessionEntity>(x => x.PartitionKey == userId, cancellationToken: ct)) list.Add(s);
        return list;
    }

    public async Task DeleteAllAsync(string userId, CancellationToken ct)
    {
        foreach (var s in await ListAsync(userId, ct)) await Table.DeleteEntityAsync(userId, s.RowKey, ETag.All, ct);
    }
}
