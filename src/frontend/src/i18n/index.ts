import i18n from 'i18next'
import LanguageDetector from 'i18next-browser-languagedetector'
import { initReactI18next } from 'react-i18next'
import en from './locales/en.json'
import sl from './locales/sl.json'
import de from './locales/de.json'
import hr from './locales/hr.json'
import it from './locales/it.json'

/** Fully supported: sl, en. Prepared (partial, falls back to English): de, hr, it. */
export const LANGUAGES = [
  { code: 'sl', label: 'Slovenščina', complete: true },
  { code: 'en', label: 'English', complete: true },
  { code: 'de', label: 'Deutsch', complete: false },
  { code: 'hr', label: 'Hrvatski', complete: false },
  { code: 'it', label: 'Italiano', complete: false },
] as const

void i18n
  .use(LanguageDetector)
  .use(initReactI18next)
  .init({
    resources: { en: { translation: en }, sl: { translation: sl }, de: { translation: de }, hr: { translation: hr }, it: { translation: it } },
    fallbackLng: 'en',
    supportedLngs: LANGUAGES.map((l) => l.code),
    nonExplicitSupportedLngs: true,
    interpolation: { escapeValue: false },
    detection: { order: ['localStorage', 'navigator'], lookupLocalStorage: 'sl.language', caches: ['localStorage'] },
    returnNull: false,
  })

i18n.on('languageChanged', (lng) => {
  document.documentElement.lang = lng
})
// The initial detection happened during init(), before the listener existed.
document.documentElement.lang = i18n.resolvedLanguage ?? i18n.language ?? 'sl'

export function currentLocale(): string {
  const lng = i18n.resolvedLanguage ?? 'en'
  return lng === 'sl' ? 'sl-SI' : lng === 'de' ? 'de-DE' : lng === 'hr' ? 'hr-HR' : lng === 'it' ? 'it-IT' : 'en-GB'
}

export default i18n
