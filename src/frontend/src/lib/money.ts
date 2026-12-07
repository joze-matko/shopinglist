/** Monetary values are integer minor units (cents) with an ISO 4217 currency code. */
export function formatMoney(minor: number, currency: string, locale: string): string {
  const digits = currencyDigits(currency)
  return new Intl.NumberFormat(locale, { style: 'currency', currency }).format(minor / 10 ** digits)
}

export function parseMoney(input: string, currency: string): number | null {
  const s = input.trim().replace(/\s/g, '').replace(',', '.')
  if (s === '') return null
  if (!/^\d{1,7}(\.\d{1,2})?$/.test(s)) return null
  return Math.round(Number(s) * 10 ** currencyDigits(currency))
}

export function minorToInput(minor: number | null, currency: string): string {
  if (minor === null) return ''
  return (minor / 10 ** currencyDigits(currency)).toFixed(currencyDigits(currency))
}

function currencyDigits(currency: string): number {
  try {
    return new Intl.NumberFormat('en', { style: 'currency', currency }).resolvedOptions().maximumFractionDigits ?? 2
  } catch {
    return 2
  }
}
