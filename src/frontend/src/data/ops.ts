import type { AppDatabase } from './db'
import type { PendingOperation, ShoppingItem, ShoppingList, ShoppingTrip } from './types'
import { normalizeName } from '@/lib/text'

/**
 * Applies an operation to the local database. Used for optimistic updates and to re-apply
 * still-pending operations on top of fresh server state ("rebase") after a sync pull.
 * Must be called inside a Dexie read-write transaction covering lists, items, trips and products.
 * Applying the same operation twice must be harmless (idempotent).
 */
export async function applyOpLocally(db: AppDatabase, op: PendingOperation, actorId: string | null): Promise<void> {
  const p = op.payload
  switch (op.type) {
    case 'list.create': {
      if (await db.lists.get(op.entityId)) return
      const now = (p.createdAt as string) ?? op.createdAt
      const list: ShoppingList = {
        id: op.entityId,
        name: String(p.name),
        colour: String(p.colour),
        icon: String(p.icon),
        householdId: (p.householdId as string | null) ?? null,
        ownerId: actorId,
        currency: String(p.currency ?? 'EUR'),
        isArchived: false,
        isFavourite: false,
        role: 'owner',
        serverVersion: 0,
        createdAt: now,
        updatedAt: now,
        lastOpenedAt: now,
        itemCount: 0,
        purchasedCount: 0,
      }
      await db.lists.put(list)
      return
    }
    case 'list.update': {
      const patch: Partial<ShoppingList> = { updatedAt: op.createdAt }
      if (typeof p.name === 'string') patch.name = p.name
      if (typeof p.colour === 'string') patch.colour = p.colour
      if (typeof p.icon === 'string') patch.icon = p.icon
      if (typeof p.currency === 'string') patch.currency = p.currency
      if (typeof p.isArchived === 'boolean') patch.isArchived = p.isArchived
      await db.lists.update(op.listId, patch)
      return
    }
    case 'list.pref': {
      if (typeof p.isFavourite === 'boolean') await db.lists.update(op.listId, { isFavourite: p.isFavourite })
      return
    }
    case 'list.delete': {
      await db.items.where('listId').equals(op.listId).delete()
      await db.members.where('listId').equals(op.listId).delete()
      await db.lists.delete(op.listId)
      return
    }
    case 'item.create': {
      if (await db.items.get(op.entityId)) return
      if (!(await db.lists.get(op.listId))) return
      const name = String(p.name)
      const item: ShoppingItem = {
        id: op.entityId,
        listId: op.listId,
        name,
        normalizedName: normalizeName(name),
        quantityMilli: Number(p.quantityMilli ?? 1000),
        unit: String(p.unit ?? 'pcs'),
        categoryId: String(p.categoryId ?? 'other'),
        note: String(p.note ?? ''),
        priority: p.priority === 1 ? 1 : 0,
        estimatedPriceMinor: (p.estimatedPriceMinor as number | null) ?? null,
        isPurchased: p.isPurchased === true,
        createdBy: actorId,
        purchasedBy: p.isPurchased === true ? actorId : null,
        createdAt: op.createdAt,
        updatedAt: op.createdAt,
        purchasedAt: p.isPurchased === true ? op.createdAt : null,
        serverVersion: 0,
        sortOrder: Number(p.sortOrder ?? Date.parse(op.createdAt)),
      }
      await db.items.put(item)
      await refreshCounters(db, op.listId)
      return
    }
    case 'item.update': {
      const existing = await db.items.get(op.entityId)
      if (!existing) return
      const patch: Partial<ShoppingItem> = { updatedAt: op.createdAt }
      if (typeof p.name === 'string') {
        patch.name = p.name
        patch.normalizedName = normalizeName(p.name)
      }
      if (typeof p.quantityMilli === 'number') patch.quantityMilli = p.quantityMilli
      if (typeof p.unit === 'string') patch.unit = p.unit
      if (typeof p.categoryId === 'string') patch.categoryId = p.categoryId
      if (typeof p.note === 'string') patch.note = p.note
      if (p.priority === 0 || p.priority === 1) patch.priority = p.priority
      if (p.estimatedPriceMinor === null || typeof p.estimatedPriceMinor === 'number') patch.estimatedPriceMinor = p.estimatedPriceMinor
      if (typeof p.sortOrder === 'number') patch.sortOrder = p.sortOrder
      if (typeof p.isPurchased === 'boolean' && p.isPurchased !== existing.isPurchased) {
        patch.isPurchased = p.isPurchased
        patch.purchasedBy = p.isPurchased ? actorId : null
        patch.purchasedAt = p.isPurchased ? op.createdAt : null
      }
      await db.items.update(op.entityId, patch)
      await refreshCounters(db, op.listId)
      return
    }
    case 'item.delete': {
      await db.items.delete(op.entityId)
      await refreshCounters(db, op.listId)
      return
    }
    case 'list.complete': {
      const list = await db.lists.get(op.listId)
      if (!list) return
      const tripId = String(p.tripId)
      const prices = (p.prices ?? {}) as Record<string, number>
      const purchasedItems = (await db.items.where('listId').equals(op.listId).toArray()).filter((i) => i.isPurchased)
      if (!(await db.trips.get(tripId)) && purchasedItems.length > 0) {
        const itemPrices = purchasedItems.map((i) => prices[i.id] ?? null)
        const known = itemPrices.filter((x): x is number => x !== null)
        const trip: ShoppingTrip = {
          id: tripId,
          listId: op.listId,
          listName: list.name,
          completedAt: op.createdAt,
          completedBy: actorId,
          itemCount: purchasedItems.length,
          totalMinor: known.length > 0 ? known.reduce((a, b) => a + b, 0) : null,
          currency: list.currency,
          items: purchasedItems.map((i, idx) => ({ name: i.name, quantityMilli: i.quantityMilli, unit: i.unit, priceMinor: itemPrices[idx] ?? null })),
        }
        await db.trips.put(trip)
        for (const i of purchasedItems) {
          const prev = await db.products.get(i.normalizedName)
          await db.products.put({
            key: i.normalizedName,
            name: i.name,
            categoryId: i.categoryId,
            lastQuantityMilli: i.quantityMilli,
            lastUnit: i.unit,
            purchaseCount: (prev?.purchaseCount ?? 0) + 1,
            addCount: prev?.addCount ?? 1,
            lastUsedAt: op.createdAt,
            lastPriceMinor: prices[i.id] ?? prev?.lastPriceMinor ?? null,
            currency: prices[i.id] !== undefined ? list.currency : (prev?.currency ?? null),
          })
        }
      }
      if (p.mode === 'reset') {
        for (const i of purchasedItems) await db.items.update(i.id, { isPurchased: false, purchasedAt: null, purchasedBy: null, updatedAt: op.createdAt })
      } else {
        await db.items.bulkDelete(purchasedItems.map((i) => i.id))
      }
      await refreshCounters(db, op.listId)
      return
    }
  }
}

export async function refreshCounters(db: AppDatabase, listId: string): Promise<void> {
  const items = await db.items.where('listId').equals(listId).toArray()
  await db.lists.update(listId, {
    itemCount: items.length,
    purchasedCount: items.filter((i) => i.isPurchased).length,
  })
}
