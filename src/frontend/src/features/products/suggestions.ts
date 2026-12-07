import type { ProductHistoryEntry } from '@/data/types'
import { normalizeName } from '@/lib/text'

/**
 * Deterministic product suggestions (no AI, no network): ranks locally cached product history.
 * Score = match quality + frequency + recency. Products already on the list (not purchased) are excluded.
 */
export function suggestProducts(query: string, products: ProductHistoryEntry[], exclude: Set<string>, limit = 6, now = Date.now()): ProductHistoryEntry[] {
  const q = normalizeName(query)
  const scored: { p: ProductHistoryEntry; score: number }[] = []
  for (const p of products) {
    if (exclude.has(p.key)) continue
    let match = 0
    if (q === '') match = 1
    else if (p.key === q) match = 5
    else if (p.key.startsWith(q)) match = 4
    else if (p.key.split(' ').some((w) => w.startsWith(q))) match = 3
    else if (p.key.includes(q)) match = 1.5
    if (match === 0) continue
    const ageDays = Math.max(0, (now - Date.parse(p.lastUsedAt)) / 86_400_000)
    const recency = 1 / (1 + ageDays / 14)
    const frequency = Math.log2(1 + p.purchaseCount * 2 + p.addCount)
    scored.push({ p, score: match * 10 + frequency * 2 + recency * 3 })
  }
  return scored.sort((a, b) => b.score - a.score || a.p.name.localeCompare(b.p.name)).slice(0, limit).map((s) => s.p)
}

/** Frequently purchased products (for quick re-add chips). */
export function frequentProducts(products: ProductHistoryEntry[], exclude: Set<string>, limit = 12): ProductHistoryEntry[] {
  return products
    .filter((p) => !exclude.has(p.key) && p.purchaseCount + p.addCount >= 2)
    .sort((a, b) => b.purchaseCount * 2 + b.addCount - (a.purchaseCount * 2 + a.addCount) || b.lastUsedAt.localeCompare(a.lastUsedAt))
    .slice(0, limit)
}
