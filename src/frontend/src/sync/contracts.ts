// Wire contracts shared with the backend (src/backend/ShoppingList.Api/Contracts).
// Keep both sides aligned; JSON uses camelCase.
import type { ListRole, OperationType } from '@/data/types'

export interface OperationDto {
  opId: string
  listId: string
  type: OperationType
  entityId: string
  baseVersion: number
  clientTime: string
  payload: Record<string, unknown>
}

export type OperationStatus = 'applied' | 'duplicate' | 'rejected' | 'forbidden' | 'not_found' | 'expired'

export interface OperationResultDto {
  opId: string
  status: OperationStatus
  code?: string
  version?: number
}

export interface ListMetaDto {
  id: string
  name: string
  colour: string
  icon: string
  householdId: string | null
  ownerId: string
  currency: string
  isArchived: boolean
  isFavourite: boolean
  createdAt: string
  updatedAt: string
  version: number
  role: ListRole
}

export interface ItemDto {
  id: string
  name: string
  quantityMilli: number
  unit: string
  categoryId: string
  note: string
  priority: 0 | 1
  estimatedPriceMinor: number | null
  isPurchased: boolean
  createdBy: string | null
  purchasedBy: string | null
  createdAt: string
  updatedAt: string
  purchasedAt: string | null
  version: number
  isDeleted: boolean
  sortOrder: number
}

export interface MemberDto {
  userId: string
  displayName: string
  role: ListRole
  source: 'direct' | 'household'
}

export interface ListChangesDto {
  listId: string
  /** unchanged: nothing new; delta: items changed since sinceVersion; full: complete snapshot; gone: deleted or access revoked. */
  status: 'unchanged' | 'delta' | 'full' | 'gone'
  version: number
  meta?: ListMetaDto
  items?: ItemDto[]
  members?: MemberDto[]
}

export interface SyncRequestDto {
  deviceId: string
  operations: OperationDto[]
  lists: { listId: string; sinceVersion: number }[]
  discover: boolean
}

export interface SyncResponseDto {
  results: OperationResultDto[]
  lists: ListChangesDto[]
  serverTime: string
}

export interface ProductHistoryDto {
  key: string
  name: string
  categoryId: string
  lastQuantityMilli: number
  lastUnit: string
  purchaseCount: number
  lastPurchasedAt: string
  lastPriceMinor: number | null
  currency: string | null
}

export interface ApiErrorDto {
  code: string
  message?: string
  correlationId?: string
}
