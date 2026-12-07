/**
 * Normalizes a product name for matching and product-history keys:
 * lower case, trimmed, collapsed whitespace, diacritics removed (č -> c, ž -> z).
 * Must stay identical to the server implementation (TextNormalizer.cs).
 */
export function normalizeName(name: string): string {
  return name
    .normalize('NFD')
    .replace(/\p{M}/gu, '')
    .toLowerCase()
    .replace(/\s+/g, ' ')
    .trim()
}
