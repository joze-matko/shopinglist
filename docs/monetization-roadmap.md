# Monetization roadmap

The MVP has **no ads, no tracking, no payments**. Abstractions exist so monetization can be added
without touching features: `src/frontend/src/monetization/index.ts`.

| Abstraction | Today | Purpose |
|---|---|---|
| `entitlements` | Core entitlement only, no paid tiers (`has(...)`; entitlements: core, supporter, no-ads, family) | Gate premium features by entitlement, not by checks scattered in UI |
| `advertising` | Disabled: `canShow(placement)` is false because the `ads` flag is off | Single place to integrate an ad SDK later, honouring consent |
| `featureFlags` | Static defaults, all off (`ads`, `payments`, `barcode`, `sponsoredOffers`) | Gradual rollout / A-B switches |

## Possible model (not decided)

- **Free**: personal and shared lists within today's limits.
- **Premium (family)**: larger limits (households, lists, history retention), price history charts,
  receipt/barcode scanning, themes. Server-side enforcement via per-user limits (the `Limits` model
  already exists; add an entitlement field on the user).
- **Ads**: only in the free tier, never in shopping mode, contextual (no personal tracking), consent
  via a CMP for EU users.

## Prerequisites before charging

Store billing (Google Play Billing / StoreKit) or a web payment provider (paid dependency — needs
approval), server-side receipt validation, entitlement sync, legal texts (terms, refunds, VAT).
