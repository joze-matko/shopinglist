using System.Buffers.Text;
using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ShoppingList.Api.Application;
using ShoppingList.Api.Auth;
using ShoppingList.Api.Infrastructure;
using ShoppingList.Api.Storage;
using static ShoppingList.Api.Tests.SecurityTests;

namespace ShoppingList.Api.Tests;

[Collection(StorageCollection.Name)]
public sealed class PasskeyTests(TestHost host)
{
    private const string Origin = "http://localhost:5173";

    private PasskeyService Passkeys => host.Get<PasskeyService>();

    private async Task<(string Token, string Email)> SetupLinkAsync()
    {
        var admin = await host.CreateUserAsync("Admin", admin: true);
        var adminService = host.Get<AdminService>();
        var entry = await adminService.AddAllowlistAsync(admin, $"{TestHost.Id()[..10]}@example.test", default);
        var link = await adminService.CreatePasskeySetupLinkAsync(admin, entry.Id, default);
        Assert.Equal(entry.Email, link.Email);
        return (link.Token, entry.Email);
    }

    private async Task<(UserEntity User, SoftAuthenticator Key)> RegisterAsync(string? token = null)
    {
        token ??= (await SetupLinkAsync()).Token;
        var options = await Passkeys.BeginRegistrationAsync(Origin, token, "Ana", default);
        var key = new SoftAuthenticator();
        var user = await Passkeys.CompleteRegistrationAsync(Origin, options.ChallengeId, key.Create(options.Options, Origin), "iPhone", default);
        return (user, key);
    }

    private async Task<UserEntity> SignInAsync(SoftAuthenticator key, string origin = Origin)
    {
        var options = await Passkeys.BeginSignInAsync(origin, default);
        return await Passkeys.CompleteSignInAsync(origin, options.ChallengeId, key.Get(options.Options, origin), default);
    }

    [Fact]
    public async Task Setup_link_creates_an_account_that_signs_in_with_its_passkey()
    {
        var (token, email) = await SetupLinkAsync();
        Assert.Equal(email, (await Passkeys.CheckSetupAsync(token, default)).Email);

        var (user, key) = await RegisterAsync(token);
        Assert.Equal(email, user.Email);
        Assert.Equal("Ana", user.DisplayName);
        Assert.Equal("Active", user.Status);
        Assert.StartsWith("passkey:", user.IdentityKey);

        var signedIn = await SignInAsync(key);
        Assert.Equal(user.UserId, signedIn.UserId);
        var stored = Assert.Single(await host.Get<IPasskeyRepository>().ListAsync(user.UserId, default));
        Assert.Equal("iPhone", stored.Name);
        Assert.Equal(1, stored.SignCount);
        Assert.NotNull(stored.LastUsedAt);

        // The link is single use, also for checking.
        await AssertApi(404, () => Passkeys.CheckSetupAsync(token, default));
        await AssertApi(404, () => Passkeys.BeginRegistrationAsync(Origin, token, "Mallory", default));
    }

    [Fact]
    public async Task Setup_links_are_refused_when_invalid_or_the_account_exists()
    {
        await AssertApi(404, () => Passkeys.CheckSetupAsync(null, default));
        await AssertApi(404, () => Passkeys.CheckSetupAsync("nonsense", default));
        var (token, _) = await SetupLinkAsync();
        var id = token.Split('.')[0];
        await AssertApi(404, () => Passkeys.CheckSetupAsync(id + ".wrong-secret-of-enough-length", default));

        // An email that already has an account (e.g. Google) must sign in that way and add a passkey in Settings.
        var admin = await host.CreateUserAsync("Admin", admin: true);
        var existing = await host.CreateUserAsync();
        await host.Get<IUserIdentityRepository>().UpsertEmailIndexAsync(existing.Email, existing.UserId, default);
        var entry = await host.Get<AdminService>().AddAllowlistAsync(admin, existing.Email, default);
        await AssertApi(409, () => host.Get<AdminService>().CreatePasskeySetupLinkAsync(admin, entry.Id, default));

        // Only administrators issue links.
        await AssertApi(403, () => host.Get<AdminService>().CreatePasskeySetupLinkAsync(existing, entry.Id, default));
    }

    [Fact]
    public async Task Two_ceremonies_cannot_redeem_the_same_link()
    {
        var (token, _) = await SetupLinkAsync();
        var first = await Passkeys.BeginRegistrationAsync(Origin, token, "A", default);
        var second = await Passkeys.BeginRegistrationAsync(Origin, token, "B", default);
        await Passkeys.CompleteRegistrationAsync(Origin, first.ChallengeId, new SoftAuthenticator().Create(first.Options, Origin), null, default);
        var ex = await Assert.ThrowsAsync<ApiException>(() => Passkeys.CompleteRegistrationAsync(Origin, second.ChallengeId, new SoftAuthenticator().Create(second.Options, Origin), null, default));
        Assert.True((int)ex.Status is 404 or 409);
    }

    [Fact]
    public async Task Forged_replayed_or_cross_origin_assertions_are_rejected()
    {
        var (user, key) = await RegisterAsync();

        // Unknown authenticator.
        var stranger = new SoftAuthenticator(key.CredentialId, user.UserId);
        await AssertApi(401, () => SignInAsync(stranger));

        // Challenge used twice.
        var options = await Passkeys.BeginSignInAsync(Origin, default);
        var assertion = key.Get(options.Options, Origin);
        await Passkeys.CompleteSignInAsync(Origin, options.ChallengeId, assertion, default);
        await AssertApi(400, () => Passkeys.CompleteSignInAsync(Origin, options.ChallengeId, assertion, default));

        // Assertion produced for another origin than the ceremony was started for.
        var other = await Passkeys.BeginSignInAsync(Origin, default);
        await AssertApi(401, () => Passkeys.CompleteSignInAsync(Origin, other.ChallengeId, key.Get(other.Options, "https://evil.example"), default));
        // Ceremony started on one origin cannot be completed from another.
        var third = await Passkeys.BeginSignInAsync(Origin, default);
        await AssertApi(400, () => Passkeys.CompleteSignInAsync("https://shop.example", third.ChallengeId, key.Get(third.Options, Origin), default));

        // Cloned authenticator (signature counter went backwards).
        var clone = key.CloneWithCounter(0);
        await AssertApi(401, () => SignInAsync(clone));

        // Disabled accounts cannot sign in.
        var profile = (await host.Get<IUserRepository>().GetAsync(user.UserId, default))!;
        profile.Status = "Disabled";
        await host.Get<IUserRepository>().UpdateAsync(profile, default);
        host.Get<UserStatusCache>().Invalidate(user.UserId);
        await AssertApi(403, () => SignInAsync(key));
    }

    [Fact]
    public async Task Signed_in_users_add_list_and_remove_passkeys()
    {
        var google = await host.CreateUserAsync("Google user");
        var options = await Passkeys.BeginAddAsync(google, Origin, default);
        var key = new SoftAuthenticator();
        var added = await Passkeys.CompleteAddAsync(google, Origin, options.ChallengeId, key.Create(options.Options, Origin), "Mac", default);
        Assert.Equal("Mac", added.Name);
        Assert.Equal(google.UserId, (await SignInAsync(key)).UserId);
        Assert.Single(await Passkeys.ListAsync(google, default));

        // Registered credentials are excluded from the next ceremony (no duplicates on the same device).
        var next = await Passkeys.BeginAddAsync(google, Origin, default);
        Assert.Contains(key.CredentialIdBase64Url, next.Options.GetProperty("excludeCredentials").ToString());

        // Another user's challenge cannot be completed.
        var other = await host.CreateUserAsync();
        await AssertApi(400, () => Passkeys.CompleteAddAsync(other, Origin, next.ChallengeId, new SoftAuthenticator().Create(next.Options, Origin), null, default));

        // A Google account may remove all of its passkeys.
        await AssertApi(404, () => Passkeys.DeleteAsync(other, added.Id, default));
        await Passkeys.DeleteAsync(google, added.Id, default);
        Assert.Empty(await Passkeys.ListAsync(google, default));
        await AssertApi(401, () => SignInAsync(key));
    }

    [Fact]
    public async Task The_last_passkey_of_a_passkey_only_account_is_kept_and_deletion_removes_all()
    {
        var (user, key) = await RegisterAsync();
        var me = new CurrentUser(user.UserId, "s", user.DisplayName, user.Email, user.EmailHash, false);
        var only = Assert.Single(await Passkeys.ListAsync(me, default));
        await AssertApi(409, () => Passkeys.DeleteAsync(me, only.Id, default));

        var options = await Passkeys.BeginAddAsync(me, Origin, default);
        var second = new SoftAuthenticator();
        await Passkeys.CompleteAddAsync(me, Origin, options.ChallengeId, second.Create(options.Options, Origin), null, default);
        await Passkeys.DeleteAsync(me, only.Id, default); // allowed now: another passkey remains
        Assert.Equal(user.UserId, (await SignInAsync(second)).UserId);
        await AssertApi(401, () => SignInAsync(key));

        await host.Get<AccountService>().DeleteAsync(me, default);
        Assert.Empty(await host.Get<IPasskeyRepository>().ListAsync(user.UserId, default));
        await AssertApi(401, () => SignInAsync(second));
    }

    [Fact]
    public async Task Expired_challenges_are_purged()
    {
        var repo = host.Get<IPasskeyRepository>();
        var id = TestHost.Id();
        await repo.AddChallengeAsync(new WebAuthnChallengeEntity { RowKey = id, Purpose = "signin", Origin = Origin, OptionsJson = "{}", ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-1) }, default);
        Assert.True(await repo.PurgeExpiredChallengesAsync(DateTimeOffset.UtcNow, default) >= 1);
        Assert.Null(await repo.TakeChallengeAsync(id, default));
    }
}

/// <summary>
/// Minimal software WebAuthn authenticator (ES256, "none" attestation, user verified). Produces the same
/// JSON a browser sends (PublicKeyCredential.toJSON()), so tests exercise the real verification path.
/// </summary>
internal sealed class SoftAuthenticator
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private uint _counter;
    private byte[]? _userHandle;

    public byte[] CredentialId { get; } = RandomNumberGenerator.GetBytes(32);
    public string CredentialIdBase64Url => B64(CredentialId);

    public SoftAuthenticator() { }

    /// <summary>A different key claiming an existing credential id and user (forgery attempt).</summary>
    public SoftAuthenticator(byte[] credentialId, string userId)
    {
        CredentialId = credentialId;
        _userHandle = Encoding.UTF8.GetBytes(userId);
    }

    public SoftAuthenticator CloneWithCounter(uint counter)
    {
        var clone = new SoftAuthenticator(CredentialId, Encoding.UTF8.GetString(_userHandle!));
        clone._key.ImportParameters(_key.ExportParameters(true));
        clone._counter = counter;
        return clone;
    }

    public JsonElement Create(JsonElement options, string origin)
    {
        var rpId = options.GetProperty("rp").GetProperty("id").GetString()!;
        _userHandle = Base64Url.DecodeFromChars(options.GetProperty("user").GetProperty("id").GetString()!);
        var clientData = ClientData("webauthn.create", options.GetProperty("challenge").GetString()!, origin);
        var p = _key.ExportParameters(false);
        var cose = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cose.WriteStartMap(5);
        cose.WriteInt32(1); cose.WriteInt32(2);   // kty: EC2
        cose.WriteInt32(3); cose.WriteInt32(-7);  // alg: ES256
        cose.WriteInt32(-1); cose.WriteInt32(1);  // crv: P-256
        cose.WriteInt32(-2); cose.WriteByteString(p.Q.X!);
        cose.WriteInt32(-3); cose.WriteByteString(p.Q.Y!);
        cose.WriteEndMap();
        var authData = new List<byte>(AuthData(rpId, 0x45)); // UP | UV | AT
        authData.AddRange(new byte[16]);                        // AAGUID
        authData.Add((byte)(CredentialId.Length >> 8));
        authData.Add((byte)CredentialId.Length);
        authData.AddRange(CredentialId);
        authData.AddRange(cose.Encode());
        var att = new CborWriter(CborConformanceMode.Ctap2Canonical);
        att.WriteStartMap(3);
        att.WriteTextString("fmt"); att.WriteTextString("none");
        att.WriteTextString("attStmt"); att.WriteStartMap(0); att.WriteEndMap();
        att.WriteTextString("authData"); att.WriteByteString([.. authData]);
        att.WriteEndMap();
        return Json(new JsonObject
        {
            ["id"] = B64(CredentialId), ["rawId"] = B64(CredentialId), ["type"] = "public-key",
            ["response"] = new JsonObject { ["clientDataJSON"] = B64(clientData), ["attestationObject"] = B64(att.Encode()), ["transports"] = new JsonArray("internal") },
            ["clientExtensionResults"] = new JsonObject(),
        });
    }

    public JsonElement Get(JsonElement options, string origin)
    {
        var rpId = options.GetProperty("rpId").GetString()!;
        var clientData = ClientData("webauthn.get", options.GetProperty("challenge").GetString()!, origin);
        _counter++;
        var authData = AuthData(rpId, 0x05); // UP | UV
        var signature = _key.SignData([.. authData, .. SHA256.HashData(clientData)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return Json(new JsonObject
        {
            ["id"] = B64(CredentialId), ["rawId"] = B64(CredentialId), ["type"] = "public-key",
            ["response"] = new JsonObject
            {
                ["clientDataJSON"] = B64(clientData), ["authenticatorData"] = B64(authData), ["signature"] = B64(signature),
                ["userHandle"] = _userHandle is null ? null : B64(_userHandle),
            },
            ["clientExtensionResults"] = new JsonObject(),
        });
    }

    private byte[] AuthData(string rpId, byte flags) =>
        [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), flags, (byte)(_counter >> 24), (byte)(_counter >> 16), (byte)(_counter >> 8), (byte)_counter];

    private static byte[] ClientData(string type, string challenge, string origin) =>
        Encoding.UTF8.GetBytes(new JsonObject { ["type"] = type, ["challenge"] = challenge, ["origin"] = origin, ["crossOrigin"] = false }.ToJsonString());

    private static string B64(byte[] data) => Base64Url.EncodeToString(data);

    private static JsonElement Json(JsonObject o) => JsonDocument.Parse(o.ToJsonString()).RootElement.Clone();
}
