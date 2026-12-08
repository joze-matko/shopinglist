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

/** Kitchen palette: tomato, basil, saffron, beetroot, blueberry, cinnamon, olive, cocoa. */
export const LIST_COLOURS = ['#ff4757', '#ff6b2c', '#ff9f0a', '#22c55e', '#14b8a6', '#3b82f6', '#8b5cf6', '#e83e8c']

/** Earlier, muted palette -> its vivid counterpart, so lists created before the restyle match the new look. */
const LEGACY_COLOURS: Record<string, string> = {
  '#d9472b': '#ff4757', '#5a8f3c': '#22c55e', '#e3a21a': '#ff9f0a', '#8c3b5e': '#e83e8c',
  '#3d6aa8': '#3b82f6', '#b5651d': '#ff6b2c', '#7b7f2a': '#14b8a6', '#5c4a42': '#8b5cf6',
}

/** Display colour of a list (stored colours are kept as-is; only their rendering is mapped). */
export function listColour(colour: string): string {
  return LEGACY_COLOURS[colour.toLowerCase()] ?? colour
}

/** Gradient fill for list tiles: a lighter tint of the colour flowing into the colour itself. */
export function listGradient(colour: string): string {
  const c = listColour(colour)
  return `linear-gradient(135deg, color-mix(in oklch, ${c} 70%, white) 0%, ${c} 100%)`
}
export const LIST_ICONS = [
  'shopping-basket', 'shopping-cart', 'store', 'chef-hat', 'cooking-pot', 'salad', 'carrot', 'fish', 'pizza', 'sandwich',
  'soup', 'cake-slice', 'coffee', 'wine', 'party-popper', 'gift', 'home', 'baby', 'dog', 'pill',
]

const CATEGORY_EMOJI: Record<string, string> = {
  produce: '🥕', bakery: '🥖', dairy: '🧀', meat: '🥩', frozen: '🧊', drinks: '🥤',
  pantry: '🫙', household: '🧽', personal: '🧴', other: '🛍️',
}

/** Decorative emoji for a category heading (custom categories get a tag). */
export function categoryEmoji(categoryId: string): string {
  return CATEGORY_EMOJI[categoryId] ?? '🏷️'
}
