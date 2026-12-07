# Shared Shopping List

Mobile-first, offline-first PWA for shared shopping lists, running on Azure serverless services at
near-zero cost. React + TypeScript frontend, .NET 10 Azure Functions backend, Azure Table Storage as
the only database.

- Works fully offline (IndexedDB) and as a guest without an account
- Share lists with people or households; concurrent edits merge without silent data loss
- Shopping mode, product history and suggestions, trip history
- Web Push notifications (aggregated, content-free)
- Admin: allowlist, registration modes (Disabled / Allowlist / InvitationOnly / Public), limits
- Slovenian and English (German, Croatian, Italian prepared)
- GDPR: data export and account deletion; no tracking or analytics

## Quick start (local, no Azure account needed)

Prerequisites: Node 22+, .NET 10 SDK, Azure Functions Core Tools v4.

```bash
npm install && npm --prefix src/frontend install
npm run dev:secrets      # generates git-ignored local.settings.json and src/frontend/.env.local
npm run dev              # Azurite + Functions (http://localhost:7071) + Vite (http://localhost:5173)
npm run seed             # optional demo data (second terminal): ana@example.com, bor@example.com
```

Sign in with the **development sign-in** form (any email; enabled only locally — see
[authentication](docs/authentication.md#development-authentication)). `ana@example.com` is the bootstrap
administrator locally (`Admin__BootstrapEmails` in `local.settings.json`).

Frontend only (no backend): `npm run web` with `VITE_BACKEND=off` → guest mode.

| Command | |
|---|---|
| `npm test` | Frontend unit tests (Vitest) + backend integration tests (xUnit, needs Azurite running) |
| `npm run test:e2e` | Playwright (guest/offline); `E2E_BACKEND=1` adds the two-user sync test (needs `npm run dev`) |
| `npm run build` | Production builds |
| `npm run init` / `seed` / `reset` | Create tables / demo data / wipe the emulator |
| `npm run backup` / `restore [name]` / `maintenance` | Backup, restore, retention job |

Frontend environment (`src/frontend/.env.local`): `VITE_API_BASE_URL`, `VITE_GOOGLE_CLIENT_ID`,
`VITE_VAPID_PUBLIC_KEY`, `VITE_DEV_AUTH`, `VITE_BACKEND=off`.

## Repository

```
src/frontend/            React PWA (Vite, Tailwind, shadcn/ui, Dexie, TanStack Query, i18next)
src/backend/ShoppingList.Api/   Azure Functions (.NET 10 isolated)
src/tools/ShoppingList.Tools/   Ops console (init, seed, allow, backup, restore, maintenance)
tests/backend/  tests/frontend/  tests/e2e/
infrastructure/bicep/    main.bicep + main.bicepparam
.github/workflows/       ci.yml (build/test), deploy.yml (manual, OIDC)
docs/                    design and operations documentation
```

## Documentation

[Architecture](docs/architecture.md) · [Table Storage rules](docs/azure-table-storage.md) ·
[Storage model](docs/storage-model.md) · [Access patterns](docs/access-patterns.md) ·
[Concurrency](docs/concurrency.md) · [Synchronization](docs/synchronization.md) ·
[Authentication](docs/authentication.md) · [Security & GDPR](docs/security.md) ·
[User management](docs/user-management.md) · [Push notifications](docs/push-notifications.md) ·
[Data retention](docs/data-retention.md) · [Backup & recovery](docs/backup-and-recovery.md) ·
[Azure deployment](docs/azure-deployment.md) · [Azure costs](docs/azure-costs.md) ·
[Mobile roadmap](docs/mobile-roadmap.md) · [Monetization roadmap](docs/monetization-roadmap.md) ·
[Development roadmap & ADRs](docs/development-roadmap.md)

## Status

Everything runs and is tested locally against Azurite. The Azure infrastructure template compiles but
has **not been deployed**; see [azure-deployment](docs/azure-deployment.md).
