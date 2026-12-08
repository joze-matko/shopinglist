# Authentication

## Flow

```
Browser                         Function App                        Google
  │ Google Identity Services ──────────────────────────────────────► (sign-in, FedCM / One Tap)
  │ ◄─────────────────────────────────── ID token (JWT, aud = our client id)
  │ POST /api/auth/google {idToken} ─►│ validate signature (Google JWKS), iss, aud, exp,
  │                                   │ email_verified → find/register user
  │ ◄── 200 {accessToken, expiresIn, user} + Set-Cookie: sl_refresh (HttpOnly, Secure, Path=/api/auth)
  │ API calls: Authorization: Bearer <accessToken>   (memory only, 15 min)
  │ POST /api/auth/refresh (cookie) ─►│ rotate refresh secret → new access token
```

- **Identity key** = `(provider, subject)`, hashed: `google:{sha256}` (or `passkey:{sha256}`, see Passkeys). The email is *not* the identity:
  an email change at Google or a second provider cannot take over an account. Automatic linking by
  email is intentionally not done.
- **Access token**: HS256 JWT (`sub`, `sid`), 15 minutes, signing key from `Auth:SigningKey`
  (≥ 32 bytes, validated at startup). Kept in a JavaScript variable only — never in localStorage.
- **Refresh token**: `{userId}.{sessionId}.{secret}` in an HttpOnly cookie; only `sha256(secret)` is
  stored (`Sessions`). Rotated on each refresh. The previous secret is accepted for 60 s (parallel
  tabs); reuse after that revokes the session (theft detection). Sessions expire after 60 days.
- **Per-request status check**: every request loads the user (60 s cache) — disabled or deleted users
  are rejected within a minute everywhere and immediately on the instance that disabled them; disabling
  also deletes all sessions.
- `localStorage` holds only non-secret account info (id, name, email) so the app can open the right
  local database offline.

## Cookies, CSRF and SameSite

| Deployment | API origin | Cookie |
|---|---|---|
| Default (no custom domain) | `func-….azurewebsites.net` (different site than `….azurestaticapps.net`) | `SameSite=None; Secure` |
| Custom domains `app.example.com` + `api.example.com` | same site | `SameSite=Lax` (recommended) |

The refresh cookie is scoped to `/api/auth`. All state-changing requests require the custom header
`X-Requested-With: shoppinglist` (forces a CORS preflight) and, when present, an allowed `Origin`.
CORS allows only the app origin(s) with credentials.

**Safari / ITP caveat:** with third-party cookies blocked, the cross-site refresh cookie may be
dropped; users then sign in again (Google auto-select/FedCM makes this one tap). A shared custom domain
avoids the issue — recommended for production.

## Registration modes

Stored in `Configuration` and changeable at runtime by administrators (Admin → Configuration).

| Mode | New users |
|---|---|
| `Disabled` | Nobody (existing users keep access) |
| `Allowlist` (default) | Only emails on the allowlist (normalized, stored as hash + email) |
| `InvitationOnly` | Only with a valid pending invitation token addressed to them (or unaddressed) |
| `Public` | Anyone with a verified Google email |

Always enforced: verified email, `MaxUsers` limit (ETag-protected counter), bootstrap administrators
(`Admin:BootstrapEmails`, deployment configuration) may always register and become `SystemAdmin`.

## Passkeys (sign-in without Google)

WebAuthn passkeys (Face ID, fingerprint, device PIN; synced by iCloud Keychain / Google Password
Manager) sit next to Google sign-in. Server: `Auth/PasskeyService.cs` (Fido2NetLib), client:
`auth/session.ts` (`@simplewebauthn/browser`). No passwords, no paid service.

- **Credentials** are discoverable (`residentKey: required`), `userVerification: required`,
  attestation `none`. The WebAuthn user handle is the `userId`, so sign-in needs no username: the
  device offers this site's passkeys, the server reads `Users(userHandle, PASSKEY:{sha256(credentialId)})`.
  Only the public key, sign counter, AAGUID and a device label are stored. A counter that goes backwards
  (cloned authenticator) is rejected; synced passkeys report 0 and are accepted.
- **Relying party** = host of the request's `Origin`, which must be one of `Cors:AllowedOrigins` (https,
  or loopback in development) — otherwise `403 origin_not_allowed`. Production RP ID is therefore
  `shop.agilis.si`; changing the app domain invalidates existing passkeys (Google sign-in keeps working).
- **Challenges** are one-time rows in `Sessions` partition `WEBAUTHN` (5 minutes, bound to origin and
  purpose; taken with an ETag-conditional delete, so a replay fails). Expired rows are purged by the daily
  maintenance run.
- **New accounts** only through an administrator's setup link (Admin → Allowlist → *Passkey link*):
  a one-time secret on the allowlist entry (`PasskeySetupHash`, 7 days), link
  `https://<app>/passkey-setup#{allowlistId}.{secret}` — in the fragment, so it never reaches server
  logs. Completing it consumes the link with a conditional update, creates the user with
  `IdentityKey = passkey:{sha256(credentialId)}` and the verified email from the allowlist, and signs in.
  If an account for the email already exists the link is refused (`account_exists`): that person signs in
  with Google and adds a passkey in Settings. The link is the administrator's explicit approval, so it
  works in every registration mode; `MaxUsers` still applies.
- **Signed-in users** add (≤ 10) and remove passkeys in Settings → Passkeys. The last passkey of a
  passkey-only account cannot be removed (`last_passkey`). Account deletion deletes all passkeys; the data
  export lists them (name and dates only).
- Error codes: `invalid_passkey`, `passkey_expired`, `setup_link_invalid`, `account_exists`,
  `passkey_limit`, `passkey_exists`, `last_passkey`, `origin_not_allowed`.
- Tests: `PasskeyTests.cs` (software authenticator, incl. replay, forgery, counter and link reuse) and
  `tests/e2e/passkey.spec.ts` (Chromium virtual authenticator against the real API).

## Development authentication

`POST /api/auth/dev {email, displayName}` exists for local development and tests only. It is enabled
only if **all** hold: `Auth:DevAuthEnabled=true`, environment `Development`, storage is the local
emulator, and the process is not running in Azure (`WEBSITE_INSTANCE_ID` absent). If the flag is set
while any other condition fails, **the application refuses to start** (`DevAuthGuard`, tested).
Bicep sets `Auth__DevAuthEnabled=false`. The client shows the dev form only in Vite dev builds with
`VITE_DEV_AUTH=true`.

## Adding providers / native apps

Implement `IExternalIdentityValidator` (e.g. Apple, Microsoft). Passkeys already cover users without a
Google account. In a Capacitor app passkeys need the platform's associated domains (`apple-app-site-association`
/ `assetlinks.json` with the `shop.agilis.si` RP ID). Native apps (Capacitor) obtain an ID
token with the platform SDK and call the same endpoint; for native clients the refresh token would be
kept in secure storage instead of a cookie (see [mobile roadmap](mobile-roadmap.md)).
