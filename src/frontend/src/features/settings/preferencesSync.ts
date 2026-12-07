import i18n from '@/i18n'
import { isSyncEnabled } from '@/auth/session'
import { api } from '@/sync/endpoints'
import { categoriesStore } from '@/hooks/useData'
import { DEFAULT_CATEGORIES } from '@/data/categories'
import type { Category } from '@/data/types'

/** Applies server-stored preferences (language, categories) after sign-in. */
export async function loadServerPreferences(): Promise<void> {
  if (!isSyncEnabled()) return
  try {
    const prefs = await api.preferences()
    if (prefs.preferredLanguage) void i18n.changeLanguage(prefs.preferredLanguage)
    if (prefs.categories?.length) {
      const merged: Category[] = prefs.categories.map((c) => {
        const builtin = DEFAULT_CATEGORIES.find((d) => d.id === c.id)
        return { ...c, labelKey: builtin && !c.isCustom ? builtin.labelKey : null }
      })
      const ids = new Set(merged.map((c) => c.id))
      categoriesStore.set([...merged, ...DEFAULT_CATEGORIES.filter((d) => !ids.has(d.id))].sort((a, b) => a.order - b.order))
    }
  } catch {
    /* offline: keep local values */
  }
}

export async function saveCategories(categories: Category[]): Promise<void> {
  categoriesStore.set(categories)
  if (!isSyncEnabled()) return
  try {
    await api.updatePreferences({ categories: categories.map(({ id, name, icon, colour, order, isCustom }) => ({ id, name, icon, colour, order, isCustom })) })
  } catch {
    /* saved locally; retried on next change */
  }
}

export async function saveLanguage(code: string): Promise<void> {
  await i18n.changeLanguage(code)
  if (!isSyncEnabled()) return
  try {
    await api.updatePreferences({ preferredLanguage: code })
  } catch {
    /* ignore */
  }
}
