// Domain types used by the local store, the sync engine and the UI.
// Wire contracts (API DTOs) live in src/sync/contracts.ts and are mapped here.

export type ListRole = 'owner' | 'editor' | 'viewer'

export interface ShoppingList {
  id: string
  name: string
  colour: string
  icon: string
  householdId: string | null
  ownerId: string | null
  currency: string
  isArchived: boolean
  /** Per-user flag (stored in the user's list index on the server). */
  isFavourite: boolean
  /** The current user's effective role. Local-only lists are always 'owner'. */
  role: ListRole
  /** Last server version applied locally; 0 = never synced. */
  serverVersion: number
  createdAt: string
  updatedAt: string
  /** Last time the user opened the list on this device (local only). */
  lastOpenedAt: string | null
  /** Cached counters for the dashboard (kept current by the local repository). */
  itemCount: number
  purchasedCount: number
}

export interface ShoppingItem {
  id: string
  listId: string
  name: string
  normalizedName: string
  /** Quantity in thousandths (1.5 kg => 1500). Avoids floating point drift. */
  quantityMilli: number
  unit: string
  categoryId: string
  note: string
  priority: 0 | 1
  /** Estimated price in minor units of the list currency (cents). */
  estimatedPriceMinor: number | null
  isPurchased: boolean
  createdBy: string | null
  purchasedBy: string | null
  createdAt: string
  updatedAt: string
  purchasedAt: string | null
  serverVersion: number
  /** Manual ordering within a category (lower first). */
  sortOrder: number
}

export interface ListMember {
  listId: string
  userId: string
  displayName: string
  role: ListRole
  source: 'direct' | 'household'
}

export interface Category {
  id: string
  /** i18n key for built-in categories; null for custom ones. */
  labelKey: string | null
  name: string
  icon: string
  colour: string
  order: number
  isCustom: boolean
}

export interface ProductHistoryEntry {
  /** Normalized product name (also the key). */
  key: string
  name: string
  categoryId: string
  lastQuantityMilli: number
  lastUnit: string
  purchaseCount: number
  addCount: number
  lastUsedAt: string
  lastPriceMinor: number | null
  currency: string | null
}

export interface ShoppingTrip {
  id: string
  listId: string
  listName: string
  completedAt: string
  completedBy: string | null
  itemCount: number
  totalMinor: number | null
  currency: string
  items: { name: string; quantityMilli: number; unit: string; priceMinor: number | null }[]
}

export type OperationType =
  | 'list.create'
  | 'list.update'
  | 'list.delete'
  | 'list.pref'
  | 'item.create'
  | 'item.update'
  | 'item.delete'
  | 'list.complete'

export interface PendingOperation {
  /** Auto-increment sequence: preserves local ordering. */
  seq?: number
  opId: string
  listId: string
  type: OperationType
  entityId: string
  payload: Record<string, unknown>
  /** Server version of the entity the client last saw (informational for conflict reporting). */
  baseVersion: number
  createdAt: string
  attempts: number
  lastError: string | null
}

export interface Household {
  id: string
  name: string
  role: 'owner' | 'member'
  members: { userId: string; displayName: string; role: 'owner' | 'member' }[]
}

export interface PendingInvitation {
  key: string
  kind: 'list' | 'household'
  targetName: string
  invitedByName: string
  role: string
  expiresAt: string
}
