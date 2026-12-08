# User management

## Roles

| Role | Scope | Can |
|---|---|---|
| `SystemAdmin` | System | Admin page: users (approve, disable, promote), allowlist, registration mode, limits, statistics |
| `User` | System | Use the app |
| `owner` | List | Everything incl. rename, delete, invite, change roles, remove members |
| `editor` | List | Add/edit/check/delete items, complete trips, rename/archive the list |
| `viewer` | List | Read; personal favourite flag |
| household `owner` | Household | Invite/remove members, rename; owner of all household lists |
| household `member` | Household | Editor of all household lists; may leave |

## First administrator (bootstrap)

Set `BOOTSTRAP_ADMIN_EMAILS` (GitHub secret → `Admin__BootstrapEmails`). On first Google sign-in such a
user is registered regardless of registration mode and gets `SystemAdmin`. Removing an email from the
setting does not demote an existing admin (use the admin page).

## Approving users without redeployment

1. Admin → **Allowlist** → add email (stored normalized and hashed), or
2. switch **Registration mode** to `InvitationOnly` (users join through list/household invitations) or
   `Public`.
3. Users in `PendingApproval` can be activated in Admin → **Users**.

### People without a Google account

Add their email to the **Allowlist**, then tap **Passkey link** on that entry and send them the link
(share sheet or copy). It works once, for 7 days, and creates an account that signs in with a passkey
(Face ID / fingerprint / device PIN). Anyone already signed in can add passkeys in Settings → Passkeys.
See [authentication](authentication.md#passkeys-sign-in-without-google).

CLI alternative: `STORAGE_ACCOUNT_NAME=… dotnet run --project src/tools/ShoppingList.Tools -- allow user@example.com`
(uses your Azure login; requires the *Storage Table Data Contributor* role).

## Limits (Admin → Configuration)

`maxUsers` 50 · `listsPerUser` 50 · `itemsPerList` 300 · `membersPerList` 20 · `householdsPerUser` 5 ·
`productHistorySize` 1000 · `shoppingHistoryRetentionDays` 365 · `changeRetentionDays` 30 ·
`idempotencyRetentionDays` 30 · `pushSubscriptionsPerUser` 10 · `notificationsPerUserPerDay` 50 ·
`maxRequestBytes` 262144 · `syncBatchSize` 100 · `invitationExpiryDays` 7 · `activeListPollSeconds` 20 ·
`dashboardPollSeconds` 90. Changes apply within 60 s (per-instance cache).

## Sharing

- **Lists**: owner → Share → invite link (optionally addressed to an email) with role editor/viewer.
  Links expire after 7 days and are single use. Addressed invitations also appear under
  "Invitations" for the recipient (and trigger a push if they are registered).
- **Households**: lists created in a household are automatically shared with all members.
- Leaving: any member can leave a list; the last owner cannot (delete or transfer first).

## Disabling and deleting

- Disable (admin): blocks sign-in and API access (≤ 60 s), deletes all sessions.
- Delete (user, Settings → Delete account): see [security](security.md#gdpr).
