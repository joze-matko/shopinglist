import type { Category } from './types'

/** Built-in categories. Labels are translated via i18n keys `categories.{id}`. */
export const DEFAULT_CATEGORIES: Category[] = [
  { id: 'produce', icon: 'apple', colour: '#22c55e' },
  { id: 'bakery', icon: 'croissant', colour: '#f59e0b' },
  { id: 'dairy', icon: 'milk', colour: '#38bdf8' },
  { id: 'meat', icon: 'beef', colour: '#ef4444' },
  { id: 'frozen', icon: 'snowflake', colour: '#6366f1' },
  { id: 'drinks', icon: 'cup-soda', colour: '#06b6d4' },
  { id: 'pantry', icon: 'wheat', colour: '#a16207' },
  { id: 'household', icon: 'spray-can', colour: '#8b5cf6' },
  { id: 'personal', icon: 'heart-pulse', colour: '#ec4899' },
  { id: 'other', icon: 'package', colour: '#64748b' },
].map((c, i) => ({ ...c, labelKey: `categories.${c.id}`, name: c.id, order: i, isCustom: false }))

export const FALLBACK_CATEGORY = 'other'

/**
 * Deterministic category suggestions for common products (no AI).
 * Keys are normalized (lower case, no diacritics). Product history overrides these.
 */
const KEYWORDS: Record<string, string[]> = {
  produce: ['apple', 'jabol', 'banan', 'tomat', 'paradiz', 'solat', 'lettuce', 'potato', 'krompir', 'onion', 'cebul', 'carrot', 'korenje', 'lemon', 'limon', 'orange', 'pomaranc', 'pepper', 'paprik', 'cucumber', 'kumar', 'garlic', 'cesen', 'grape', 'grozdj', 'berry', 'jagod', 'avocado'],
  bakery: ['bread', 'kruh', 'roll', 'zemlj', 'croissant', 'rogljic', 'bagel', 'toast', 'pecivo', 'bun'],
  dairy: ['milk', 'mleko', 'cheese', 'sir', 'yogurt', 'jogurt', 'butter', 'maslo', 'cream', 'smetan', 'egg', 'jajc', 'skuta'],
  meat: ['chicken', 'piscan', 'beef', 'govedin', 'pork', 'svinjin', 'fish', 'riba', 'salmon', 'losos', 'ham', 'sunka', 'salama', 'sausage', 'klobas', 'mince', 'meso', 'meat', 'tuna', 'tun'],
  frozen: ['frozen', 'zamrz', 'ice cream', 'sladoled', 'pizza'],
  drinks: ['water', 'voda', 'juice', 'sok', 'beer', 'pivo', 'wine', 'vino', 'coffee', 'kava', 'tea', 'caj', 'cola'],
  pantry: ['rice', 'riz', 'pasta', 'testenin', 'flour', 'moka', 'sugar', 'sladkor', 'salt', 'sol', 'oil', 'olje', 'cereal', 'kosmic', 'beans', 'fizol', 'sauce', 'omak', 'honey', 'med', 'chocolate', 'cokolad'],
  household: ['detergent', 'prasek', 'soap', 'milo', 'toilet', 'toaletn', 'paper', 'papir', 'sponge', 'goba', 'bag', 'vreck', 'cleaner', 'cistil', 'foil', 'folij'],
  personal: ['shampoo', 'sampon', 'toothpaste', 'zobna', 'deodorant', 'razor', 'brivn', 'cream', 'krema', 'tissue', 'robck'],
}

export function suggestCategory(normalizedName: string): string | null {
  for (const [category, words] of Object.entries(KEYWORDS)) {
    if (words.some((w) => normalizedName.includes(w))) return category
  }
  return null
}

export const LIST_COLOURS = ['#16a34a', '#0ea5e9', '#8b5cf6', '#f97316', '#e11d48', '#eab308', '#14b8a6', '#64748b']
export const LIST_ICONS = ['shopping-cart', 'shopping-basket', 'store', 'home', 'gift', 'party-popper', 'utensils', 'baby', 'dog', 'pill']
