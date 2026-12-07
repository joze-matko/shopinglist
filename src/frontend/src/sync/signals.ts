/** Decoupled notification from the repository to the sync engine (avoids import cycles). */
type Listener = () => void
const listeners = new Set<Listener>()

export function signalLocalChange(): void {
  listeners.forEach((l) => l())
}

export function onLocalChange(listener: Listener): () => void {
  listeners.add(listener)
  return () => listeners.delete(listener)
}
