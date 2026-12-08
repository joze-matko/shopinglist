# Development roadmap

## Implementation checklist (status)

| Phase | Item | Status |
|---|---|---|
| 1 Local-first app | React PWA, lists/items, shopping mode, IndexedDB, offline, install, sl + en | ✅ |
| 2 Azure backend | Functions (.NET 10 isolated), Table Storage repositories, Google auth, allowlist, secure API, sync engine, Azurite | ✅ (local) |
| 3 Sharing | Households, invitations, shared lists, roles, concurrent updates, repairable indexes | ✅ |
| 4 Notifications | Web Push, subscriptions, preferences, outbox + queue delivery | ✅ (mock-tested; real push services not verified) |
| 5 Production readiness | Bicep, GitHub Actions (OIDC), cost estimate, security tests, retention, backup/restore | ✅ written & compiled; **not deployed** |
| 6 Future platform | Capacitor-ready abstractions, feature flags, ads/entitlement abstractions | ✅ abstractions only |

## Next (priority order)

1. **First deployment** (needs approval): run the Deploy workflow, verify sign-in, sync, push on real
   devices (Android Chrome, iOS Home-Screen PWA), backup job.
2. Custom domain for app + API (`SameSite=Lax`, avoids Safari third-party-cookie issues).
3. Translate `de`, `hr`, `it` (keys prepared, currently fall back to English).
4. Accessibility audit with a screen reader; Lighthouse PWA/performance run on the deployed app.
5. Price history per product (data already captured in trips).
6. Drag-and-drop item ordering (`SortOrder` exists).
7. Global rate limiting if abuse appears (e.g. counter rows in Table Storage per user/minute).
8. Native apps (see [mobile-roadmap](mobile-roadmap.md)).
9. Optional: barcode scanning, recipe import, receipt OCR — only with free/on-device components.

## Architecture decision records (summary)

| # | Decision | Status |
|---|---|---|
| ADR-1 | Table Storage only; one partition per list with META ETag as lock | Accepted |
| ADR-2 | Authoritative membership rows; indexes for discovery only | Accepted |
| ADR-3 | Idempotent client operations + versioned delta sync, field-level LWW, delete wins | Accepted |
| ADR-4 | Own access/refresh tokens after server-side Google validation (no paid IdP, no SWA auth) | Accepted |
| ADR-5 | Flex Consumption standalone Function App + CORS (SWA Free cannot link it) | Accepted |
| ADR-6 | Adaptive polling + Web Push instead of SignalR/WebSockets | Accepted |
| ADR-7 | Notification outbox in the list partition, queue-triggered, at-most-once | Accepted |
| ADR-8 | Expiry index table instead of scans for retention | Accepted |
| ADR-9 | Logical JSONL backups with restore that forces full client resync | Accepted |
| ADR-10 | Managed identity only; shared-key access disabled on the storage account | Accepted |
| ADR-11 | Passkeys (WebAuthn, Fido2NetLib) as the non-Google sign-in; accounts only via admin one-time setup links, no passwords or email delivery | Accepted |

Details and trade-offs: [architecture](architecture.md), [concurrency](concurrency.md),
[synchronization](synchronization.md), [authentication](authentication.md).

## Assumptions made without asking

- West Europe, EUR, single production environment.
- Google and passkeys are the sign-in methods; passkey-only accounts are created by an administrator's setup link.
- Default limits (50 users, 300 items/list, 20 members) suit a family/friends deployment and are
  changeable at runtime.
- Weekly backups with up to 7 days recovery point are acceptable.
- Push delivery at-most-once is acceptable (missed pushes are covered by polling).
