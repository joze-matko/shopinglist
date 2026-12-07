import { createStore, useStore } from '@/lib/store'

export type Theme = 'light' | 'dark' | 'system'
const KEY = 'sl.theme'
export const themeStore = createStore<Theme>((localStorage.getItem(KEY) as Theme | null) ?? 'system')

function apply(theme: Theme) {
  const dark = theme === 'dark' || (theme === 'system' && window.matchMedia('(prefers-color-scheme: dark)').matches)
  document.documentElement.classList.toggle('dark', dark)
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', dark ? '#0a0a0a' : '#ffffff')
}

export function initTheme(): void {
  apply(themeStore.get())
  themeStore.subscribe(() => {
    localStorage.setItem(KEY, themeStore.get())
    apply(themeStore.get())
  })
  window.matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => apply(themeStore.get()))
}

export function useTheme(): [Theme, (t: Theme) => void] {
  return [useStore(themeStore), themeStore.set]
}

export function resolvedTheme(): 'light' | 'dark' {
  return document.documentElement.classList.contains('dark') ? 'dark' : 'light'
}
