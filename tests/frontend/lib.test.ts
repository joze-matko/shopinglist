import { describe, expect, it } from 'vitest'
import { parseQuantity, parseQuickAdd, toMilli } from '@/lib/quantity'
import { normalizeName } from '@/lib/text'
import { parseMoney } from '@/lib/money'
import { suggestProducts, frequentProducts } from '@/features/products/suggestions'
import { groupItems } from '@/features/lists/grouping'
import { DEFAULT_CATEGORIES, suggestCategory } from '@/data/categories'
import type { ProductHistoryEntry, ShoppingItem } from '@/data/types'

describe('quantities', () => {
  it('stores quantities as integer thousandths', () => {
    expect(toMilli(1.5)).toBe(1500)
    expect(toMilli(0.1 + 0.2)).toBe(300)
    expect(parseQuantity('1,25')).toBe(1250)
    expect(parseQuantity('abc')).toBeNull()
    expect(parseQuantity('1.2345')).toBeNull()
  })
  it('parses quick-add text', () => {
    expect(parseQuickAdd('2 kg jabolka')).toEqual({ name: 'jabolka', quantityMilli: 2000, unit: 'kg' })
    expect(parseQuickAdd('mleko 3x')).toEqual({ name: 'mleko', quantityMilli: 3000, unit: 'pcs' })
    expect(parseQuickAdd('kruh')).toEqual({ name: 'kruh', quantityMilli: null, unit: null })
    expect(parseQuickAdd('0,5 l smetana')).toEqual({ name: 'smetana', quantityMilli: 500, unit: 'l' })
  })
})

describe('text', () => {
  it('normalizes diacritics, case and whitespace (must match server)', () => {
    expect(normalizeName('  Čokoladni   ŽELE ')).toBe('cokoladni zele')
    expect(normalizeName('Šumeča Voda')).toBe('sumeca voda')
  })
  it('suggests categories deterministically', () => {
    expect(suggestCategory('mleko')).toBe('dairy')
    expect(suggestCategory('jabolka')).toBe('produce')
    expect(suggestCategory('xyz')).toBeNull()
  })
})

describe('money', () => {
  it('parses into minor units', () => {
    expect(parseMoney('1,99', 'EUR')).toBe(199)
    expect(parseMoney('10', 'EUR')).toBe(1000)
    expect(parseMoney('1.999', 'EUR')).toBeNull()
  })
})

const product = (key: string, purchaseCount: number, addCount: number, daysAgo: number): ProductHistoryEntry => ({
  key, name: key, categoryId: 'other', lastQuantityMilli: 1000, lastUnit: 'pcs', purchaseCount, addCount,
  lastUsedAt: new Date(Date.UTC(2026, 0, 31) - daysAgo * 86_400_000).toISOString(), lastPriceMinor: null, currency: null,
})

describe('suggestions', () => {
  const now = Date.UTC(2026, 0, 31)
  const products = [product('mleko', 10, 12, 1), product('mlecna cokolada', 1, 1, 60), product('kruh', 5, 5, 2), product('jogurt mlecni', 2, 2, 3)]
  it('ranks prefix matches and frequent products first', () => {
    const r = suggestProducts('mle', products, new Set(), 5, now).map((p) => p.key)
    expect(r[0]).toBe('mleko')
    expect(r).toContain('jogurt mlecni')
    expect(r).not.toContain('kruh')
  })
  it('excludes items already on the list', () => {
    expect(suggestProducts('mle', products, new Set(['mleko']), 5, now).map((p) => p.key)).not.toContain('mleko')
  })
  it('lists frequent products', () => {
    expect(frequentProducts(products, new Set()).map((p) => p.key).slice(0, 2)).toEqual(['mleko', 'kruh'])
  })
})

describe('grouping', () => {
  const item = (id: string, categoryId: string, isPurchased: boolean, priority: 0 | 1 = 0): ShoppingItem => ({
    id, listId: 'l', name: id, normalizedName: id, quantityMilli: 1000, unit: 'pcs', categoryId, note: '', priority, estimatedPriceMinor: null,
    isPurchased, createdBy: null, purchasedBy: null, createdAt: '', updatedAt: '', purchasedAt: isPurchased ? '2026-01-01' : null, serverVersion: 0, sortOrder: 0,
  })
  it('groups by category order and moves purchased items to the bottom', () => {
    const g = groupItems([item('a', 'dairy', false), item('b', 'produce', false), item('c', 'dairy', true), item('d', 'unknown', false), item('e', 'dairy', false, 1)], DEFAULT_CATEGORIES)
    expect(g.open.map((x) => x.category.id)).toEqual(['produce', 'dairy', 'other'])
    expect(g.open[1]!.items.map((i) => i.id)).toEqual(['e', 'a'])
    expect(g.purchased.map((i) => i.id)).toEqual(['c'])
  })
})
