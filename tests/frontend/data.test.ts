import { beforeEach, describe, expect, it } from 'vitest'
import { getDb, openAccountDatabase, deleteAccountDatabase, GUEST_ACCOUNT, currentAccountId } from '@/data/db'
import { addItem, completeTrip, createList, deleteItem, togglePurchased, updateItem } from '@/data/repository'
import { applyOpLocally } from '@/data/ops'
import { applyListChange } from '@/sync/engine'
import { authStore } from '@/auth/session'
import type { ItemDto, ListMetaDto } from '@/sync/contracts'
import type { PendingOperation } from '@/data/types'

let n = 0
async function freshAccount(signedIn: boolean) {
  const id = signedIn ? `user-${++n}` : GUEST_ACCOUNT
  if (!signedIn) await deleteAccountDatabase(GUEST_ACCOUNT)
  openAccountDatabase(id)
  authStore.set({ account: signedIn ? { userId: id, displayName: 'U', email: 'u@example.com', isAdmin: false, preferredLanguage: null } : null, status: signedIn ? 'signed-in' : 'guest' })
  return id
}

describe('local repository', () => {
  beforeEach(async () => {
    await freshAccount(true)
  })

  it('applies mutations optimistically and queues one operation each', async () => {
    const listId = await createList({ name: 'Weekly' })
    const itemId = await addItem(listId, { name: 'Mleko' })
    const item = (await getDb().items.get(itemId!))!
    expect(item.categoryId).toBe('dairy')
    await togglePurchased(item)
    const ops = await getDb().ops.orderBy('seq').toArray()
    expect(ops.map((o) => o.type)).toEqual(['list.create', 'item.create', 'item.update'])
    expect(ops[2]!.payload).toEqual({ isPurchased: true })
    expect((await getDb().lists.get(listId))!.purchasedCount).toBe(1)
  })

  it('sends only changed fields in item updates', async () => {
    const listId = await createList({ name: 'L' })
    const itemId = (await addItem(listId, { name: 'Kruh', quantityMilli: 1000 }))!
    const item = (await getDb().items.get(itemId))!
    await updateItem(item, { name: 'Kruh', quantityMilli: 2000, note: '' })
    const last = (await getDb().ops.orderBy('seq').last())!
    expect(last.payload).toEqual({ quantityMilli: 2000 })
  })

  it('does not queue operations for guest (local-only) accounts', async () => {
    await freshAccount(false)
    expect(currentAccountId()).toBe(GUEST_ACCOUNT)
    const listId = await createList({ name: 'Guest' })
    await addItem(listId, { name: 'Jajca' })
    expect(await getDb().ops.count()).toBe(0)
    expect(await getDb().items.count()).toBe(1)
  })

  it('completes a trip: history entry, product history and removal of purchased items', async () => {
    const listId = await createList({ name: 'L' })
    const a = (await addItem(listId, { name: 'Banane' }))!
    await addItem(listId, { name: 'Riž' })
    await togglePurchased((await getDb().items.get(a))!)
    const list = (await getDb().lists.get(listId))!
    const tripId = await completeTrip(list, { mode: 'remove', prices: { [a]: 199 } })
    const trip = (await getDb().trips.get(tripId))!
    expect(trip.itemCount).toBe(1)
    expect(trip.totalMinor).toBe(199)
    expect(await getDb().items.where('listId').equals(listId).count()).toBe(1)
    expect((await getDb().products.get('banane'))!.purchaseCount).toBe(1)
    expect((await getDb().products.get('banane'))!.lastPriceMinor).toBe(199)
  })

  it('applying the same operation twice is harmless (idempotent)', async () => {
    const listId = await createList({ name: 'L' })
    const ops = await getDb().ops.toArray()
    await applyOpLocally(getDb(), ops[0]!, null)
    expect(await getDb().lists.count()).toBe(1)
    const itemId = (await addItem(listId, { name: 'X' }))!
    const del = { ...ops[0]!, type: 'item.delete', entityId: itemId, payload: {} } as PendingOperation
    await deleteItem((await getDb().items.get(itemId))!)
    await applyOpLocally(getDb(), del, null)
    expect(await getDb().items.count()).toBe(0)
  })

  it('keeps separate databases per account (no data leakage after switching)', async () => {
    const first = currentAccountId()
    await createList({ name: 'Private of first' })
    await freshAccount(true)
    expect(currentAccountId()).not.toBe(first)
    expect(await getDb().lists.count()).toBe(0)
  })
})

const meta = (id: string, version: number): ListMetaDto => ({
  id, name: 'Server name', colour: '#000', icon: 'store', householdId: null, ownerId: 'o', currency: 'EUR', isArchived: false,
  isFavourite: false, createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-02T00:00:00Z', version, role: 'editor',
})
const dto = (id: string, version: number, extra: Partial<ItemDto> = {}): ItemDto => ({
  id, name: id, quantityMilli: 1000, unit: 'pcs', categoryId: 'other', note: '', priority: 0, estimatedPriceMinor: null, isPurchased: false,
  createdBy: 'o', purchasedBy: null, createdAt: '2026-01-01T00:00:00Z', updatedAt: '2026-01-01T00:00:00Z', purchasedAt: null, version, isDeleted: false, sortOrder: 0, ...extra,
})

describe('applying server changes', () => {
  beforeEach(async () => {
    await freshAccount(true)
  })

  it('full snapshot replaces items but keeps pending local creates', async () => {
    const db = getDb()
    await applyListChange(db, { listId: 'L1', status: 'full', version: 5, meta: meta('L1', 5), items: [dto('a', 3), dto('b', 5)], members: [] }, [])
    await db.items.put({ ...(await db.items.get('a'))!, id: 'local-new' })
    await db.items.put({ ...(await db.items.get('a'))!, id: 'stale' })
    const pending = [{ opId: 'o', listId: 'L1', type: 'item.create', entityId: 'local-new', payload: {}, baseVersion: 0, createdAt: '', attempts: 0, lastError: null }] as PendingOperation[]
    await applyListChange(db, { listId: 'L1', status: 'full', version: 6, meta: meta('L1', 6), items: [dto('a', 6)], members: [] }, pending)
    const ids = (await db.items.where('listId').equals('L1').primaryKeys()).sort()
    expect(ids).toEqual(['a', 'local-new'])
    expect((await db.lists.get('L1'))!.serverVersion).toBe(6)
  })

  it('delta applies tombstones and updates', async () => {
    const db = getDb()
    await applyListChange(db, { listId: 'L2', status: 'full', version: 2, meta: meta('L2', 2), items: [dto('a', 1), dto('b', 2)] }, [])
    await applyListChange(db, { listId: 'L2', status: 'delta', version: 4, items: [dto('a', 3, { isDeleted: true }), dto('b', 4, { isPurchased: true })] }, [])
    expect(await db.items.get('a')).toBeUndefined()
    expect((await db.items.get('b'))!.isPurchased).toBe(true)
  })

  it('gone removes the list unless our own create is still pending', async () => {
    const db = getDb()
    await applyListChange(db, { listId: 'L3', status: 'full', version: 1, meta: meta('L3', 1), items: [dto('x', 1)] }, [])
    const pendingCreate = [{ opId: 'o', listId: 'L3', type: 'list.create', entityId: 'L3', payload: {}, baseVersion: 0, createdAt: '', attempts: 0, lastError: null }] as PendingOperation[]
    await applyListChange(db, { listId: 'L3', status: 'gone', version: 0 }, pendingCreate)
    expect(await db.lists.get('L3')).toBeDefined()
    await applyListChange(db, { listId: 'L3', status: 'gone', version: 0 }, [])
    expect(await db.lists.get('L3')).toBeUndefined()
    expect(await db.items.where('listId').equals('L3').count()).toBe(0)
  })
})
