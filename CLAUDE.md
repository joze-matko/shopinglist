# CLAUDE.md

Shared shopping list PWA. Local-first React client + .NET 10 Azure Functions + Azure Table Storage.
Read `docs/architecture.md` first for anything non-trivial.

## Stack
- Frontend `src/frontend`: React 19, TypeScript strict, Vite, Tailwind v4, shadcn/ui, TanStack Query,
  Dexie (IndexedDB), vite-plugin-pwa (injectManifest SW in `src/sw.ts`), i18next, Zod.
- Backend `src/backend/ShoppingList.Api`: Azure Functions isolated worker, `Azure.Data.Tables`,
  `Azure.Identity`, Lib.Net.Http.WebPush. Tools console `src/tools/ShoppingList.Tools`.
- Infra: `infrastructure/bicep/main.bicep` (SWA Free, Flex Consumption FC1, Storage LRS, managed identity).

## Commands
- `npm run dev:secrets` once, then `npm run dev` (Azurite + func :7071 + Vite :5173); `npm run seed`.
- Tests: `npm --prefix src/frontend test`, `npm --prefix src/frontend run typecheck`,
  `dotnet test tests/backend/ShoppingList.Api.Tests` (needs Azurite: `npm run azurite`),
  `npm run test:e2e` (`E2E_BACKEND=1` for the backend sync test).
- Run builds and tests after each change; all must pass before committing.

## Package pins (do not bump without testing `func start`)
- `Microsoft.Azure.Functions.Worker.Extensions.Storage.Queues` 5.5.4 (newer pulls Extensions 10 → host load failure).
- `Microsoft.ApplicationInsights.WorkerService` 2.23.0 (3.x breaks Worker.ApplicationInsights).

## Table Storage rules (see docs/azure-table-storage.md)
- Design from access patterns; no table scans on user paths (only admin stats/backups).
- List partition PK=listId: `META`, `ITEM:{id}`, `MEMBER:{uid}`, `NOTIFY`, `OP:{opId}`. Every list write
  is one EGT that includes `UpdateReplace(META, etag)`; on 412 reload and re-apply (ListWriter).
- Authorization only from authoritative rows (list `MEMBER:` / household `MEMBER:`). `UserLists`,
  `UserHouseholds`, invitation `R:`/`T:` partitions are indexes: never authorize from them; repair them.
- Cross-partition: authoritative write first, index second, repairable.
- Integers for money/quantities, UTC `DateTimeOffset`, `SchemaVersion` on entities, readers tolerate
  missing properties. Keys use `:`; validate ids (`[A-Za-z0-9_-]{1,64}`); escape filters with `Keys.Q`.
- Keep wire DTOs in `Contracts/Dtos.cs` and `src/frontend/src/sync/contracts.ts` in sync.

## Conventions
- Client mutations: `data/repository.ts` applies locally and enqueues an idempotent op in one Dexie
  transaction; never call the API directly for list data.
- Server ops statuses: applied/duplicate/rejected/forbidden/not_found/expired. Contention → 503 busy (transient).
- All user-visible strings via i18next (`sl` and `en` must both be complete).
- Services are stateless singletons; Azure SDK types stay in `Storage/`.

## Security requirements
- No secrets in Git (`local.settings.json`, `.env.local` are generated and ignored).
- Access token in memory only; refresh token only in the HttpOnly cookie. Never use localStorage for tokens.
- Dev auth must stay guarded by `DevAuthGuard` (startup fails if misconfigured).
- Never log item text, notes, tokens or emails. No analytics/tracking.
- Storage: managed identity only; never hand keys or SAS to clients.
- Non-members get not_found/gone (never reveal existence).

## Azure cost constraints
- Allowed: SWA Free, Flex Consumption (no always-ready), Storage LRS (tables, queue, blobs), App
  Insights with daily cap. Forbidden: SQL, Cosmos, Redis, App Service plans, AKS, SignalR,
  Notification Hubs, VMs, paid auth, paid third-party services.
- Never deploy or create Azure resources, or add paid dependencies, without explicit user approval.
- Polling intervals are the main cost driver (docs/azure-costs.md).

## Docs
docs/: architecture, azure-table-storage, storage-model, access-patterns, concurrency, synchronization,
authentication, security, user-management, push-notifications, data-retention, backup-and-recovery,
azure-deployment, azure-costs, mobile-roadmap, monetization-roadmap, development-roadmap (checklist + ADRs).
Keep them aligned with code.
