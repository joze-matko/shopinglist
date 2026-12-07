/**
 * Monetization abstractions. Everything is disabled in the MVP: all features are free, no ads are
 * shown and no advertising or payment SDK is loaded. See docs/monetization-roadmap.md.
 */
export type Entitlement = 'core' | 'supporter' | 'no-ads' | 'family'

export interface EntitlementService {
  has(entitlement: Entitlement): boolean
}

export type AdPlacement = 'dashboard' | 'trip-complete' | 'product-history'

export interface AdvertisingService {
  /** Returns false in shopping mode and whenever ads are disabled; never blocks functionality. */
  canShow(placement: AdPlacement): boolean
}

export type FeatureFlag = 'ads' | 'payments' | 'barcode' | 'sponsoredOffers'

export interface FeatureFlagService {
  isEnabled(flag: FeatureFlag): boolean
}

const flags: Record<FeatureFlag, boolean> = { ads: false, payments: false, barcode: false, sponsoredOffers: false }

export const featureFlags: FeatureFlagService = {
  isEnabled: (flag) => flags[flag],
}

export const entitlements: EntitlementService = {
  // All core functionality is free.
  has: (e) => e === 'core',
}

export const advertising: AdvertisingService = {
  canShow: (placement) => featureFlags.isEnabled('ads') && !entitlements.has('no-ads') && placement !== undefined,
}
