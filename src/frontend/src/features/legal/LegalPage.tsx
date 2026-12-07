import { useTranslation } from 'react-i18next'
import { PageHeader } from '@/components/common/PageHeader'

/**
 * Privacy policy and terms of use. Text in [BRACKETS] are placeholders that must be replaced with
 * the operator's legal and business information before public launch (see docs/security.md).
 */
export function LegalPage({ kind }: { kind: 'privacy' | 'terms' }) {
  const { t } = useTranslation()
  const sections = t(`legal.${kind}Sections`, { returnObjects: true }) as { h: string; p: string }[]
  return (
    <>
      <PageHeader title={t(`legal.${kind}`)} back />
      <article className="mx-auto grid max-w-2xl gap-4 px-4 py-4 text-sm leading-relaxed">
        <p className="rounded-xl bg-amber-100 p-3 text-amber-900 dark:bg-amber-950 dark:text-amber-200">{t('legal.placeholderNotice')}</p>
        {Array.isArray(sections) && sections.map((s, i) => (
          <section key={i}>
            <h2 className="mb-1 font-semibold">{s.h}</h2>
            <p className="whitespace-pre-line text-muted-foreground">{s.p}</p>
          </section>
        ))}
      </article>
    </>
  )
}
