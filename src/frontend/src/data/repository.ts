import { getDb, type AppDatabase } from './db'
import { applyOpLocally } from './ops'
import type { OperationType, PendingOperation, ShoppingItem, ShoppingList } from './types'
import { DEFAULT_CATEGORIES, FALLBACK_CATEGORY, LIST_COLOURS, suggestCategory } from './categories'
import { currentUserId, isSyncEnabled } from '@/auth/session'
import { newId, nowIso } from '@/lib/ids'
import { normalizeName } from '@/lib/text'
import { signalLocalChange } from '@/sync/signals'

/** Hard client-side limits (the server enforces its own, configurable limits). */
export const LIMITS = { listName: 60, itemName: 80, note: 300, itemsPerList: 300 }

const TABLES = ['lists', 'items', 'ops', 'products', 'trips', 'members'] as const

/**
 * Executes one logical mutation: applies the operation locally and, when the account syncs,
 * appends it to the pending queue in the same IndexedDB transaction. Either both happen or neither.
 */
async function mutate(type: OperationType, listId: string, entityId: string, payload: Record<string, unknown>, baseVersion = 0): Promise<void> {
  const db = getDb()
  const op: PendingOperation = {
    opId: newId(),
    listId,
    type,
    entityId,
    payload,
    baseVersion,
    createdAt: nowIso(),
    attempts: 0,
    lastError: null,
  }
  await db.transaction('rw', TABLES.map((t) => db[t]), async () => {
    await applyOpLocally(db, op, currentUserId())
    if (isSyncEnabled()) await db.ops.add(op)
  })
  signalLocalChange()
}

export async function createList(input: { name: string; colour?: string; icon?: string; householdId?: string | null; currency?: string }): Promise<string> {
  const id = newId()
  await mutate('list.create', id, id, {
    name: input.name.trim().slice(0, LIMITS.listName),
    colour: input.colour ?? LIST_COLOURS[0],
    icon: input.icon ?? 'shopping-basket',
    householdId: input.householdId ?? null,
    currency: input.currency ?? 'EUR',
    createdAt: nowIso(),
  })
  return id
}

export async function updateList(list: ShoppingList, patch: Partial<Pick<ShoppingList, 'name' | 'colour' | 'icon' | 'isArchived' | 'currency'>>): Promise<void> {
  const clean = { ...patch }
  if (clean.name !== undefined) clean.name = clean.name.trim().slice(0, LIMITS.listName)
  await mutate('list.update', list.id, list.id, clean, list.serverVersion)
}

export async function setFavourite(list: ShoppingList, isFavourite: boolean): Promise<void> {
  await mutate('list.pref', list.id, list.id, { isFavourite })
}

export async function deleteList(list: ShoppingList): Promise<void> {
  await mutate('list.delete', list.id, list.id, {}, list.serverVersion)
}

export async function markListOpened(listId: string): Promise<void> {
  await getDb().lists.update(listId, { lastOpenedAt: nowIso() })
}

/** Duplicates a list (optionally only unpurchased items) — used for "reuse previous list". */
export async function duplicateList(list: ShoppingList, name: string, onlyUnpurchased: boolean): Promise<string> {
  const items = await getDb().items.where('listId').equals(list.id).toArray()
  const id = await createList({ name, colour: list.colour, icon: list.icon, householdId: list.householdId, currency: list.currency })
  for (const i of items.filter((x) => !onlyUnpurchased || !x.isPurchased)) {
    await addItem(id, { name: i.name, quantityMilli: i.quantityMilli, unit: i.unit, categoryId: i.categoryId, note: i.note, priority: i.priority, estimatedPriceMinor: i.estimatedPriceMinor })
  }
  return id
}

export interface NewItemInput {
  name: string
  quantityMilli?: number | null
  unit?: string | null
  categoryId?: string | null
  note?: string
  priority?: 0 | 1
  estimatedPriceMinor?: number | null
}

export async function addItem(listId: string, input: NewItemInput): Promise<string | null> {
  const name = input.name.trim().slice(0, LIMITS.itemName)
  if (!name) return null
  const db = getDb()
  if ((await db.items.where('listId').equals(listId).count()) >= LIMITS.itemsPerList) throw new Error('limit_items')
  const key = normalizeName(name)
  const history = await db.products.get(key)
  const id = newId()
  await mutate('item.create', listId, id, {
    name,
    quantityMilli: input.quantityMilli ?? history?.lastQuantityMilli ?? 1000,
    unit: input.unit ?? history?.lastUnit ?? 'pcs',
    categoryId: input.categoryId ?? history?.categoryId ?? suggestCategory(key) ?? FALLBACK_CATEGORY,
    note: (input.note ?? '').slice(0, LIMITS.note),
    priority: input.priority ?? 0,
    estimatedPriceMinor: input.estimatedPriceMinor ?? history?.lastPriceMinor ?? null,
    isPurchased: false,
    sortOrder: Date.now(),
  })
  await rememberProduct(db, id)
  return id
}

/** Local-only product memory used for autocomplete; server history is updated on trip completion. */
async function rememberProduct(db: AppDatabase, itemId: string): Promise<void> {
  const item = await db.items.get(itemId)
  if (!item) return
  const prev = await db.products.get(item.normalizedName)
  await db.products.put({
    key: item.normalizedName,
    name: item.name,
    categoryId: item.categoryId,
    lastQuantityMilli: item.quantityMilli,
    lastUnit: item.unit,
    purchaseCount: prev?.purchaseCount ?? 0,
    addCount: (prev?.addCount ?? 0) + 1,
    lastUsedAt: nowIso(),
    lastPriceMinor: item.estimatedPriceMinor ?? prev?.lastPriceMinor ?? null,
    currency: prev?.currency ?? null,
  })
}

export type ItemPatch = Partial<Pick<ShoppingItem, 'name' | 'quantityMilli' | 'unit' | 'categoryId' | 'note' | 'priority' | 'estimatedPriceMinor' | 'isPurchased' | 'sortOrder'>>

export async function updateItem(item: ShoppingItem, patch: ItemPatch): Promise<void> {
  const clean: Record<string, unknown> = {}
  for (const [k, v] of Object.entries(patch)) {
    if (v !== undefined && (item as unknown as Record<string, unknown>)[k] !== v) clean[k] = v
  }
  if (typeof clean.name === 'string') clean.name = clean.name.trim().slice(0, LIMITS.itemName)
  if (typeof clean.note === 'string') clean.note = clean.note.slice(0, LIMITS.note)
  if (Object.keys(clean).length === 0) return
  await mutate('item.update', item.listId, item.id, clean, item.serverVersion)
}

export async function togglePurchased(item: ShoppingItem): Promise<void> {
  await mutate('item.update', item.listId, item.id, { isPurchased: !item.isPurchased }, item.serverVersion)
}

export async function deleteItem(item: ShoppingItem): Promise<void> {
  await mutate('item.delete', item.listId, item.id, {}, item.serverVersion)
}

/** Restores a deleted item (undo) by re-creating it with a new id. */
export async function restoreItem(item: ShoppingItem): Promise<void> {
  await addItem(item.listId, item)
}

export async function completeTrip(list: ShoppingList, options: { mode: 'remove' | 'reset'; prices: Record<string, number> }): Promise<string> {
  const tripId = newId()
  await mutate('list.complete', list.id, list.id, { tripId, mode: options.mode, prices: options.prices }, list.serverVersion)
  return tripId
}

export function categoryLabelKey(categoryId: string): string | null {
  return DEFAULT_CATEGORIES.some((c) => c.id === categoryId) ? `categories.${categoryId}` : null
}

/**
 * Copies data created while signed out (guest database) into a newly signed-in account by
 * generating fresh create operations. Returns the number of imported lists.
 */
export async function importGuestData(guest: AppDatabase): Promise<number> {
  const lists = await guest.lists.toArray()
  for (const l of lists) {
    const id = await createList({ name: l.name, colour: l.colour, icon: l.icon, currency: l.currency })
    const items = await guest.items.where('listId').equals(l.id).toArray()
    for (const i of items) await addItem(id, i)
  }
  const products = await guest.products.toArray()
  if (products.length > 0) await getDb().products.bulkPut(products)
  return lists.length
}
