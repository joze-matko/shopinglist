import type { Category, ShoppingItem } from '@/data/types'

export interface ItemGroup {
  category: Category
  items: ShoppingItem[]
}

/** Groups open items by category (user-defined category order), purchased items separately at the bottom. */
export function groupItems(items: ShoppingItem[], categories: Category[]): { open: ItemGroup[]; purchased: ShoppingItem[] } {
  const order = new Map(categories.map((c, i) => [c.id, i]))
  const byCat = new Map<string, ShoppingItem[]>()
  const purchased: ShoppingItem[] = []
  for (const item of items) {
    if (item.isPurchased) {
      purchased.push(item)
      continue
    }
    const key = order.has(item.categoryId) ? item.categoryId : 'other'
    byCat.set(key, [...(byCat.get(key) ?? []), item])
  }
  const open = [...byCat.entries()]
    .map(([id, list]) => ({
      category: categories.find((c) => c.id === id) ?? categories.find((c) => c.id === 'other')!,
      items: list.sort((a, b) => b.priority - a.priority || a.sortOrder - b.sortOrder || a.name.localeCompare(b.name)),
    }))
    .sort((a, b) => (order.get(a.category.id) ?? 999) - (order.get(b.category.id) ?? 999))
  purchased.sort((a, b) => (b.purchasedAt ?? '').localeCompare(a.purchasedAt ?? ''))
  return { open, purchased }
}
