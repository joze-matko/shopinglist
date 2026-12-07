import { getDb } from '@/data/db'
import { isSyncEnabled } from '@/auth/session'
import { api } from '@/sync/endpoints'

/** Refreshes the locally cached households (needed offline to create household lists). */
export async function refreshHouseholds(): Promise<void> {
  if (!isSyncEnabled()) return
  const households = await api.households()
  const db = getDb()
  await db.transaction('rw', db.households, async () => {
    await db.households.clear()
    await db.households.bulkPut(households.map((h) => ({ id: h.id, name: h.name, role: h.role, members: h.members.map((m) => ({ userId: m.userId, displayName: m.displayName, role: m.role })) })))
  })
}
