import type { TFunction } from 'i18next'
import type { Category } from '@/data/types'

export function categoryName(c: Category, t: TFunction): string {
  return c.labelKey ? t(c.labelKey) : c.name
}
