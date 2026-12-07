/** Globally unique, client-generated identifiers (UUID v4). */
export function newId(): string {
  return crypto.randomUUID()
}

export function nowIso(): string {
  return new Date().toISOString()
}
