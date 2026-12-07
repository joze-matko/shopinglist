import { useSyncExternalStore } from 'react'
import { useLiveQuery } from 'dexie-react-hooks'
import { currentAccountId, getDb, onDatabaseChanged } from '@/data/db'
import type { Category, ListMember, ProductHistoryEntry, ShoppingItem, ShoppingList, ShoppingTrip } from '@/data/types'
import { DEFAULT_CATEGORIES } from '@/data/categories'
import { createStore, useStore } from '@/lib/store'

/** Re-renders when the active account database changes (sign-in, sign-out, account switch). */
export function useAccountKey(): string {
  return useSyncExternalStore(onDatabaseChanged, currentAccountId, currentAccountId)
}

export function useLists(): ShoppingList[] | undefined {
  const key = useAccountKey()
  return useLiveQuery(() => getDb().lists.toArray(), [key])
}

export function useList(listId: string | undefined): ShoppingList | null | undefined {
  const key = useAccountKey()
  return useLiveQuery(async () => (listId ? ((await getDb().lists.get(listId)) ?? null) : null), [key, listId])
}

export function useItems(listId: string | undefined): ShoppingItem[] | undefined {
  const key = useAccountKey()
  return useLiveQuery(() => (listId ? getDb().items.where('listId').equals(listId).toArray() : []), [key, listId])
}

export function useMembers(listId: string | undefined): ListMember[] | undefined {
  const key = useAccountKey()
  return useLiveQuery(() => (listId ? getDb().members.where('listId').equals(listId).toArray() : []), [key, listId])
}

export function useProducts(): ProductHistoryEntry[] | undefined {
  const key = useAccountKey()
  return useLiveQuery(() => getDb().products.orderBy('lastUsedAt').reverse().limit(2000).toArray(), [key])
}

export function useTrips(): ShoppingTrip[] | undefined {
  const key = useAccountKey()
  return useLiveQuery(() => getDb().trips.orderBy('completedAt').reverse().limit(200).toArray(), [key])
}

export function usePendingOpsCount(listId?: string): number {
  const key = useAccountKey()
  return useLiveQuery(() => (listId ? getDb().ops.where('listId').equals(listId).count() : getDb().ops.count()), [key, listId]) ?? 0
}

/** Custom categories + ordering (stored in user preferences; local copy in localStorage). */
const CATEGORY_KEY = 'sl.categories'
function loadCategories(): Category[] {
  try {
    const raw = localStorage.getItem(CATEGORY_KEY)
    if (raw) {
      const saved = JSON.parse(raw) as Category[]
      const ids = new Set(saved.map((c) => c.id))
      return [...saved, ...DEFAULT_CATEGORIES.filter((c) => !ids.has(c.id))].sort((a, b) => a.order - b.order)
    }
  } catch {
    /* ignore corrupt value */
  }
  return DEFAULT_CATEGORIES
}
export const categoriesStore = createStore<Category[]>(loadCategories())
categoriesStore.subscribe(() => localStorage.setItem(CATEGORY_KEY, JSON.stringify(categoriesStore.get())))

export function useCategories(): Category[] {
  return useStore(categoriesStore)
}
