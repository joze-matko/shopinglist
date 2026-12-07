import Dexie, { type Table } from 'dexie'
import type {
  Household,
  ListMember,
  PendingInvitation,
  PendingOperation,
  ProductHistoryEntry,
  ShoppingItem,
  ShoppingList,
  ShoppingTrip,
} from './types'

export interface KeyValue {
  key: string
  value: unknown
}

/**
 * One IndexedDB database per account. The guest (signed-out) account uses `sl-guest`;
 * signed-in users get `sl-u-{userId}`. Data from different accounts is never mixed, so an
 * account switch can never expose another user's cached lists.
 *
 * Schema migrations: add a new `this.version(n)` block — never edit an existing one.
 * Dexie upgrades in place and keeps all rows (including the pending `ops` queue), so an
 * application update cannot discard unsynchronized changes.
 */
export class AppDatabase extends Dexie {
  lists!: Table<ShoppingList, string>
  items!: Table<ShoppingItem, string>
  members!: Table<ListMember, [string, string]>
  ops!: Table<PendingOperation, number>
  products!: Table<ProductHistoryEntry, string>
  trips!: Table<ShoppingTrip, string>
  households!: Table<Household, string>
  invitations!: Table<PendingInvitation, string>
  kv!: Table<KeyValue, string>

  constructor(name: string) {
    super(name)
    this.version(1).stores({
      lists: 'id, householdId, updatedAt, lastOpenedAt',
      items: 'id, listId, normalizedName',
      members: '[listId+userId], listId',
      ops: '++seq, opId, listId, entityId',
      products: 'key, lastUsedAt, purchaseCount',
      trips: 'id, listId, completedAt',
      households: 'id',
      invitations: 'key',
      kv: 'key',
    })
  }
}

export const GUEST_ACCOUNT = 'guest'

export function databaseNameFor(accountId: string): string {
  return accountId === GUEST_ACCOUNT ? 'sl-guest' : `sl-u-${accountId}`
}

let current: { accountId: string; db: AppDatabase } | null = null
const listeners = new Set<() => void>()

/** Opens (or switches to) the database for the given account. */
export function openAccountDatabase(accountId: string): AppDatabase {
  if (current?.accountId === accountId) return current.db
  current?.db.close()
  current = { accountId, db: new AppDatabase(databaseNameFor(accountId)) }
  listeners.forEach((l) => l())
  return current.db
}

export function getDb(): AppDatabase {
  if (!current) return openAccountDatabase(GUEST_ACCOUNT)
  return current.db
}

export function currentAccountId(): string {
  return current?.accountId ?? GUEST_ACCOUNT
}

export function onDatabaseChanged(listener: () => void): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}

/** Permanently deletes an account's local data (logout / account deletion). */
export async function deleteAccountDatabase(accountId: string): Promise<void> {
  if (current?.accountId === accountId) {
    current.db.close()
    current = null
  }
  await Dexie.delete(databaseNameFor(accountId))
}

export async function getKv<T>(key: string, fallback: T): Promise<T> {
  const row = await getDb().kv.get(key)
  return row === undefined ? fallback : (row.value as T)
}

export async function setKv(key: string, value: unknown): Promise<void> {
  await getDb().kv.put({ key, value })
}
