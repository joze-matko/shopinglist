import { syncConfig } from '@/config'
import { authStore, isSyncEnabled, refreshSession } from '@/auth/session'
import { getDb, getKv, onDatabaseChanged, setKv, type AppDatabase } from '@/data/db'
import { applyOpLocally, refreshCounters } from '@/data/ops'
import type { ListMember, PendingOperation, ShoppingItem, ShoppingList } from '@/data/types'
import { createStore } from '@/lib/store'
import { normalizeName } from '@/lib/text'
import { ApiError, apiFetch, apiJson } from './api'
import type { ItemDto, ListChangesDto, ListMetaDto, OperationResultDto, ProductHistoryDto, SyncRequestDto, SyncResponseDto } from './contracts'
import { onLocalChange } from './signals'

export type SyncState = 'local-only' | 'signed-out' | 'synced' | 'syncing' | 'pending' | 'offline' | 'error'

export interface SyncStatus {
  state: SyncState
  pendingCount: number
  lastSyncedAt: string | null
  lastError: string | null
  /** Operations the server refused (shown once to the user, then cleared). */
  rejected: { opId: string; type: string; status: string; code?: string }[]
}

export const syncStatus = createStore<SyncStatus>({ state: 'local-only', pendingCount: 0, lastSyncedAt: null, lastError: null, rejected: [] })

const DEVICE_KEY = 'sl.deviceId'

export function deviceId(): string {
  let id = localStorage.getItem(DEVICE_KEY)
  if (!id) {
    id = crypto.randomUUID()
    localStorage.setItem(DEVICE_KEY, id)
  }
  return id
}

interface SyncRequestOptions {
  discover?: boolean
  listIds?: string[]
  immediate?: boolean
}

/**
 * Local-first synchronization engine.
 *  - Pushes queued operations in batches (item-level mutations, never whole lists).
 *  - Pulls incremental changes per list using server versions.
 *  - Triggers: startup, local change (debounced), connectivity regained, app visible,
 *    push message, manual refresh, and light polling while a shared list is open.
 *  - Never polls while the document is hidden.
 */
class SyncEngine {
  private running: Promise<void> | null = null
  private wanted: { discover: boolean; listIds: Set<string> } | null = null
  private debounceTimer: number | undefined
  private pollTimer: number | undefined
  private retryTimer: number | undefined
  private backoffMs = 0
  private activeListId: string | null = null
  private started = false
  private productsSyncedForSession = false

  start(): void {
    if (this.started) return
    this.started = true
    onLocalChange(() => this.scheduleDebounced())
    onDatabaseChanged(() => {
      this.productsSyncedForSession = false
      void this.updatePendingCount()
    })
    authStore.subscribe(() => {
      if (authStore.get().status === 'signed-in') this.request({ discover: true, immediate: true })
      void this.updatePendingCount()
    })
    window.addEventListener('online', () => {
      if (authStore.get().status === 'restoring') void refreshSession()
      this.request({ discover: true, immediate: true })
    })
    window.addEventListener('offline', () => this.setState('offline'))
    document.addEventListener('visibilitychange', () => {
      if (document.visibilityState === 'visible') {
        if (authStore.get().status === 'restoring') void refreshSession()
        this.request({ discover: true, immediate: true })
      }
      this.resetPolling()
    })
    navigator.serviceWorker?.addEventListener('message', (e: MessageEvent) => {
      const data = e.data as { type?: string; listId?: string } | undefined
      if (data?.type === 'sync') this.request({ discover: true, listIds: data.listId ? [data.listId] : [], immediate: true })
    })
    void this.updatePendingCount()
    this.request({ discover: true, immediate: true })
    this.resetPolling()
  }

  /** The list currently on screen: polled more frequently while visible. */
  setActiveList(listId: string | null): void {
    this.activeListId = listId
    this.resetPolling()
    if (listId) this.request({ listIds: [listId], immediate: true })
  }

  request(options: SyncRequestOptions = {}): void {
    this.wanted ??= { discover: false, listIds: new Set() }
    if (options.discover) this.wanted.discover = true
    options.listIds?.forEach((id) => this.wanted!.listIds.add(id))
    if (options.immediate) {
      window.clearTimeout(this.debounceTimer)
      void this.run()
    } else {
      this.scheduleDebounced()
    }
  }

  private scheduleDebounced(): void {
    void this.updatePendingCount()
    window.clearTimeout(this.debounceTimer)
    this.debounceTimer = window.setTimeout(() => void this.run(), syncConfig.debounceMs)
  }

  private resetPolling(): void {
    window.clearInterval(this.pollTimer)
    if (document.visibilityState !== 'visible') return
    const interval = this.activeListId ? syncConfig.activeListPollMs : syncConfig.dashboardPollMs
    this.pollTimer = window.setInterval(() => {
      if (document.visibilityState !== 'visible' || !navigator.onLine) return
      if (this.activeListId) this.request({ listIds: [this.activeListId], immediate: true })
      else this.request({ discover: true, immediate: true })
    }, interval)
  }

  private setState(state: SyncState, lastError: string | null = null): void {
    syncStatus.set((s) => ({ ...s, state, lastError, lastSyncedAt: state === 'synced' ? new Date().toISOString() : s.lastSyncedAt }))
  }

  private async updatePendingCount(): Promise<void> {
    const pendingCount = await getDb().ops.count()
    syncStatus.set((s) => {
      let state = s.state
      if (!isSyncEnabled()) state = authStore.get().account ? 'signed-out' : 'local-only'
      else if (authStore.get().status === 'expired') state = 'signed-out'
      else if (authStore.get().status === 'restoring') state = 'offline'
      else if (state === 'synced' && pendingCount > 0) state = 'pending'
      else if (state === 'pending' && pendingCount === 0) state = 'synced'
      else if (state === 'local-only' || state === 'signed-out') state = pendingCount > 0 ? 'pending' : 'synced'
      return { ...s, pendingCount, state }
    })
  }

  /** Runs sync cycles until nothing is left to do. Single-flight. */
  run(): Promise<void> {
    if (this.running) return this.running
    this.running = (async () => {
      try {
        while (await this.cycle()) {
          /* keep going while operations remain */
        }
      } finally {
        this.running = null
      }
    })()
    return this.running
  }

  /** One request/response round. Returns true when another round is needed immediately. */
  private async cycle(): Promise<boolean> {
    if (!isSyncEnabled() || authStore.get().status !== 'signed-in') {
      await this.updatePendingCount()
      return false
    }
    if (!navigator.onLine) {
      this.setState('offline')
      return false
    }
    const db = getDb()
    const wanted = this.wanted ?? { discover: false, listIds: new Set<string>() }
    this.wanted = null
    const ops = await db.ops.orderBy('seq').limit(syncConfig.batchSize).toArray()
    if (ops.length === 0 && !wanted.discover && wanted.listIds.size === 0) {
      await this.updatePendingCount()
      return false
    }

    const knownLists = await db.lists.toArray()
    const listIds = new Set<string>(wanted.listIds)
    ops.forEach((o) => listIds.add(o.listId))
    if (wanted.discover) knownLists.forEach((l) => listIds.add(l.id))
    const versions = new Map(knownLists.map((l) => [l.id, l.serverVersion]))

    const request: SyncRequestDto = {
      deviceId: deviceId(),
      operations: ops.map((o) => ({
        opId: o.opId,
        listId: o.listId,
        type: o.type,
        entityId: o.entityId,
        baseVersion: o.baseVersion,
        clientTime: o.createdAt,
        payload: o.payload,
      })),
      lists: [...listIds].map((listId) => ({ listId, sinceVersion: versions.get(listId) ?? 0 })),
      discover: wanted.discover,
    }

    this.setState('syncing')
    let response: SyncResponseDto
    try {
      response = await apiJson<SyncResponseDto>('sync', { method: 'POST', body: request })
    } catch (e) {
      // Put the request back so nothing is lost, then back off.
      const newer = this.wanted as { discover: boolean; listIds: Set<string> } | null
      this.wanted = { discover: (newer?.discover ?? false) || wanted.discover, listIds: new Set([...wanted.listIds, ...(newer?.listIds ?? [])]) }
      await this.handleFailure(db, ops, e)
      return false
    }

    this.backoffMs = 0
    window.clearTimeout(this.retryTimer)
    await this.applyResponse(db, response)
    await this.syncProductHistory(db)
    const remaining = await db.ops.count()
    syncStatus.set((s) => ({ ...s, pendingCount: remaining }))
    if (remaining > 0 && ops.length === syncConfig.batchSize) return true
    this.setState(remaining > 0 ? 'pending' : 'synced')
    return this.wanted !== null
  }

  private async handleFailure(db: AppDatabase, ops: PendingOperation[], e: unknown): Promise<void> {
    const err = e instanceof ApiError ? e : new ApiError(0, 'network_error')
    if (err.status === 401) {
      this.setState('signed-out', err.code)
      return
    }
    if (!err.isTransient && ops.length > 0) {
      // A batch-level client error (e.g. payload too large): count attempts and quarantine the oldest op
      // after repeated failures so a single bad operation cannot block the queue forever.
      const first = ops[0]!
      if (first.attempts >= 4) {
        await db.ops.delete(first.seq!)
        syncStatus.set((s) => ({ ...s, rejected: [...s.rejected, { opId: first.opId, type: first.type, status: 'rejected', code: err.code }] }))
      } else {
        await db.ops.update(first.seq!, { attempts: first.attempts + 1, lastError: err.code })
      }
    }
    this.setState(err.status === 0 && !navigator.onLine ? 'offline' : 'error', err.code)
    // Exponential backoff with full jitter.
    this.backoffMs = Math.min(syncConfig.maxBackoffMs, Math.max(2000, this.backoffMs * 2))
    const delay = Math.round(this.backoffMs / 2 + Math.random() * (this.backoffMs / 2))
    window.clearTimeout(this.retryTimer)
    this.retryTimer = window.setTimeout(() => void this.run(), delay)
  }

  private async applyResponse(db: AppDatabase, response: SyncResponseDto): Promise<void> {
    const actor = authStore.get().account?.userId ?? null
    const rejected: SyncStatus['rejected'] = []
    await db.transaction('rw', [db.lists, db.items, db.members, db.ops, db.trips, db.products], async () => {
      // 1. Acknowledge processed operations (any final status removes them from the queue).
      const byId = new Map<string, OperationResultDto>(response.results.map((r) => [r.opId, r]))
      const pending = await db.ops.toArray()
      for (const op of pending) {
        const result = byId.get(op.opId)
        if (!result) continue
        await db.ops.delete(op.seq!)
        if (result.status !== 'applied' && result.status !== 'duplicate') {
          rejected.push({ opId: op.opId, type: op.type, status: result.status, code: result.code })
        }
      }
      // 2. Apply server state.
      const stillPending = await db.ops.orderBy('seq').toArray()
      const touched = new Set<string>()
      for (const change of response.lists) {
        await applyListChange(db, change, stillPending)
        touched.add(change.listId)
      }
      // 3. Rebase: re-apply operations the server has not seen yet on top of the server state.
      for (const op of stillPending) {
        if (touched.has(op.listId)) await applyOpLocally(db, op, actor)
      }
      for (const listId of touched) if (await db.lists.get(listId)) await refreshCounters(db, listId)
    })
    if (rejected.length > 0) syncStatus.set((s) => ({ ...s, rejected: [...s.rejected, ...rejected] }))
  }

  /** Downloads server-side product history once per session (conditional request, 304 when unchanged). */
  private async syncProductHistory(db: AppDatabase): Promise<void> {
    if (this.productsSyncedForSession) return
    this.productsSyncedForSession = true
    try {
      const etag = await getKv<string | null>('productsEtag', null)
      const res = await apiFetch('products/history', { headers: etag ? { 'If-None-Match': etag } : {} })
      if (res.status === 304) return
      const rows = (await res.json()) as ProductHistoryDto[]
      await db.transaction('rw', db.products, async () => {
        for (const r of rows) {
          const local = await db.products.get(r.key)
          await db.products.put({
            key: r.key,
            name: local?.name ?? r.name,
            categoryId: local?.categoryId ?? r.categoryId,
            lastQuantityMilli: local?.lastQuantityMilli ?? r.lastQuantityMilli,
            lastUnit: local?.lastUnit ?? r.lastUnit,
            purchaseCount: Math.max(local?.purchaseCount ?? 0, r.purchaseCount),
            addCount: local?.addCount ?? r.purchaseCount,
            lastUsedAt: local && local.lastUsedAt > r.lastPurchasedAt ? local.lastUsedAt : r.lastPurchasedAt,
            lastPriceMinor: r.lastPriceMinor ?? local?.lastPriceMinor ?? null,
            currency: r.currency ?? local?.currency ?? null,
          })
        }
      })
      await setKv('productsEtag', res.headers.get('ETag'))
    } catch {
      this.productsSyncedForSession = false
    }
  }
}

function toItem(listId: string, d: ItemDto): ShoppingItem {
  return {
    id: d.id,
    listId,
    name: d.name,
    normalizedName: normalizeName(d.name),
    quantityMilli: d.quantityMilli,
    unit: d.unit,
    categoryId: d.categoryId,
    note: d.note,
    priority: d.priority,
    estimatedPriceMinor: d.estimatedPriceMinor,
    isPurchased: d.isPurchased,
    createdBy: d.createdBy,
    purchasedBy: d.purchasedBy,
    createdAt: d.createdAt,
    updatedAt: d.updatedAt,
    purchasedAt: d.purchasedAt,
    serverVersion: d.version,
    sortOrder: d.sortOrder,
  }
}

function toList(meta: ListMetaDto, existing: ShoppingList | undefined): ShoppingList {
  return {
    id: meta.id,
    name: meta.name,
    colour: meta.colour,
    icon: meta.icon,
    householdId: meta.householdId,
    ownerId: meta.ownerId,
    currency: meta.currency,
    isArchived: meta.isArchived,
    isFavourite: meta.isFavourite,
    role: meta.role,
    serverVersion: meta.version,
    createdAt: meta.createdAt,
    updatedAt: meta.updatedAt,
    lastOpenedAt: existing?.lastOpenedAt ?? null,
    itemCount: existing?.itemCount ?? 0,
    purchasedCount: existing?.purchasedCount ?? 0,
  }
}

export async function applyListChange(db: AppDatabase, change: ListChangesDto, pending: PendingOperation[]): Promise<void> {
  const hasPending = pending.some((o) => o.listId === change.listId)
  const existing = await db.lists.get(change.listId)
  switch (change.status) {
    case 'unchanged':
      return
    case 'gone':
      // Deleted on the server or access revoked. Keep it only while our own unsent create is queued.
      if (hasPending && pending.some((o) => o.listId === change.listId && o.type === 'list.create')) return
      await db.items.where('listId').equals(change.listId).delete()
      await db.members.where('listId').equals(change.listId).delete()
      await db.lists.delete(change.listId)
      await db.ops.where('listId').equals(change.listId).delete()
      return
    case 'full':
    case 'delta': {
      if (change.meta) await db.lists.put(toList(change.meta, existing))
      else if (existing) await db.lists.update(change.listId, { serverVersion: change.version })
      if (change.status === 'full') {
        const serverIds = new Set((change.items ?? []).filter((i) => !i.isDeleted).map((i) => i.id))
        const pendingCreates = new Set(pending.filter((o) => o.type === 'item.create').map((o) => o.entityId))
        const local = await db.items.where('listId').equals(change.listId).primaryKeys()
        const stale = local.filter((id) => !serverIds.has(id) && !pendingCreates.has(id))
        await db.items.bulkDelete(stale)
      }
      for (const dto of change.items ?? []) {
        if (dto.isDeleted) await db.items.delete(dto.id)
        else await db.items.put(toItem(change.listId, dto))
      }
      if (change.members) {
        await db.members.where('listId').equals(change.listId).delete()
        const members: ListMember[] = change.members.map((m) => ({ listId: change.listId, userId: m.userId, displayName: m.displayName, role: m.role, source: m.source }))
        await db.members.bulkPut(members)
      }
      return
    }
  }
}

export const syncEngine = new SyncEngine()
