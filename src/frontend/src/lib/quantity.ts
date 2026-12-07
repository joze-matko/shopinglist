/** Quantities are stored as integer thousandths to avoid floating point drift. */
export const MILLI = 1000
export const MAX_QUANTITY_MILLI = 1_000_000_000

export function toMilli(value: number): number {
  if (!Number.isFinite(value) || value < 0) return 0
  return Math.min(Math.round(value * MILLI), MAX_QUANTITY_MILLI)
}

export function fromMilli(milli: number): number {
  return milli / MILLI
}

/** Parses user input such as "1,5", "2", "0.25". Returns null when invalid. */
export function parseQuantity(input: string): number | null {
  const s = input.trim().replace(',', '.')
  if (s === '') return null
  if (!/^\d{1,9}(\.\d{1,3})?$/.test(s)) return null
  return toMilli(Number(s))
}

export function formatQuantity(milli: number, locale: string): string {
  return new Intl.NumberFormat(locale, { maximumFractionDigits: 3 }).format(fromMilli(milli))
}

export const UNITS = ['pcs', 'kg', 'g', 'l', 'ml', 'pack', 'bottle', 'can', 'box', 'bunch'] as const
export type Unit = (typeof UNITS)[number]

/**
 * Parses quick-add text like "2 kg apples", "apples 2kg", "3x milk" into name, quantity and unit.
 * Deterministic and locale-tolerant; falls back to the whole text as the name.
 */
export function parseQuickAdd(text: string): { name: string; quantityMilli: number | null; unit: string | null } {
  const t = text.trim().replace(/\s+/g, ' ')
  const unitPattern = '(kg|g|l|ml|kos|pcs|x)'
  const lead = new RegExp(`^(\\d+(?:[.,]\\d{1,3})?)\\s*${unitPattern}?\\s+(.+)$`, 'i')
  const trail = new RegExp(`^(.+?)\\s+(\\d+(?:[.,]\\d{1,3})?)\\s*${unitPattern}?$`, 'i')
  let m = lead.exec(t)
  if (m) return build(m[3]!, m[1]!, m[2])
  m = trail.exec(t)
  if (m) return build(m[1]!, m[2]!, m[3])
  return { name: t, quantityMilli: null, unit: null }

  function build(name: string, qty: string, unit: string | undefined) {
    const u = unit?.toLowerCase()
    const mapped = u === undefined || u === 'x' || u === 'kos' ? 'pcs' : u
    return { name: name.trim(), quantityMilli: parseQuantity(qty), unit: unit === undefined ? null : mapped }
  }
}
