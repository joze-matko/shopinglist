# Azure costs

Prices verified with the Azure Retail Prices API (West Europe). Function prices are published in USD;
converted at ≈ 0.86 EUR/USD. Prices change — re-check before relying on them.

| Service | Price | Free allowance |
|---|---|---|
| Table Storage (LRS) | €0.0003 per 10 000 transactions (all types); €0.041 per GB-month | — |
| Queue Storage (LRS, v2) | €0.0036 per 10 000 operations | — |
| Blob Hot LRS | €0.0179 per GB-month; writes €0.0492 / reads €0.0039 per 10 000 | — |
| Functions Flex Consumption (on demand) | $0.40 per million executions; $0.000026 per GB-s | 250 000 executions + 100 000 GB-s per subscription per month |
| Static Web Apps Free | €0 | 100 GB bandwidth/month, 2 custom domains |
| Log Analytics | ≈ €2.3 per GB ingested | 5 GB/month per billing account; we cap at 0.1 GB/day |
| Bandwidth (egress) | — | First 100 GB/month free |

No always-ready instances, no SignalR, no Notification Hubs, no Key Vault, no database server.

## Usage model (assumptions)

- 40 % of registered users are active on a given day.
- An active user causes ≈ 80 API executions/day (mutations debounced; polling only while the app is
  visible: 20 s on an open list, 90 s on the dashboard; no polling in background).
- Average execution 0.1 s on a 512 MB instance → 0.05 GB-s (conservative: Flex bills per instance, and
  concurrent requests on one instance share it).
- ≈ 5 storage transactions per execution + background work.
- ≈ 50 KB stored per user (lists, items, history).

## Monthly estimate

| Registered users | Executions | GB-s | Table transactions | Functions | Storage | **Total / month** |
|---:|---:|---:|---:|---:|---:|---:|
| 10 | 9.6 k | 0.5 k | 0.05 M | €0 (free grant) | < €0.01 | **≈ €0** |
| 100 | 96 k | 4.9 k | 0.5 M | €0 (free grant) | €0.02 | **≈ €0.02** |
| 1 000 | 0.96 M | 49 k | 5 M | €0.24 | €0.18 | **≈ €0.50** |
| 10 000 | 9.6 M | 0.49 M | 50 M | €12 | €1.8 | **≈ €14** |
| 50 000 | 48 M | 2.5 M | 252 M | €69 | €9 | **≈ €80** (+ SWA Standard ≈ €9 if bandwidth exceeds 100 GB) |

Logs stay within the free 5 GB thanks to the daily cap (sampling is enabled in `host.json`).
The free Flex grant is per subscription: other Flex apps in the same subscription share it.

## Cost levers (in order of impact)

1. **Polling intervals** (`activeListPollSeconds`, `dashboardPollSeconds`, runtime-configurable): the
   dominant cost driver at scale. Doubling them nearly halves executions.
2. **Memory size**: 512 MB is the smallest Flex size; keep it.
3. `maximumInstanceCount` caps the burst cost and the abuse ceiling (default 10).
4. Unchanged lists cost 1–2 transactions and no payload (`unchanged` / 304).
5. Notifications only for shared lists, aggregated, with a per-user daily cap.

## Guards

- Budget alert (Bicep `monthlyBudget`, default 10, e-mails at 80 % actual / 100 % forecast).
- Log Analytics daily cap 0.1 GB.
- `MaxUsers` (default 50) and other limits prevent unbounded growth.
- No shared keys or public containers that could be abused.
