import { useMemo, useState } from 'react';
import { Link } from 'react-router-dom';
import { useCompaniesAdmin } from '../../api/adminLookupQueries';
import { Card, ErrorText, Input, StatusPill } from '../../components/ui';
import { matchesWords } from '../../lib/foldText';
import { AddCompanyForm } from './AddCompanyForm';
import { useLanguage } from '../../i18n/LanguageContext';

export default function CompaniesPage() {
  const { t } = useLanguage();
  const companies = useCompaniesAdmin();
  const [typed, setTyped] = useState('');
  // The firms are all here already, so the search is made on them, as it is typed: by the name, the address or the contact.
  const shown = useMemo(
    () => (companies.data ?? []).filter((c) => matchesWords([c.name, c.address, c.contactInfo].filter(Boolean).join(' '), typed)),
    [companies.data, typed]
  );

  return (
    <div className="space-y-6">
      <div>
        <h1 className="text-xl font-bold text-slate-900">{t('companies_title')}</h1>
        <p className="mt-1 text-sm text-slate-600">{t('companies_subtitle')}</p>
      </div>

      <AddCompanyForm />

      <div className="max-w-sm">
        <Input type="search" aria-label={t('companies_searchAria')} placeholder={t('companies_searchPlaceholder')} value={typed} onChange={(e) => setTyped(e.target.value)} />
      </div>

      {companies.isError && <ErrorText>{t('companies_loadError')}</ErrorText>}
      <Card className="divide-y divide-slate-100">
        {shown.map((c) => (
          <Link
            key={c.id}
            to={`/companies/${c.id}`}
            className="flex items-center justify-between gap-3 px-4 py-3 text-sm transition hover:bg-slate-50"
          >
            <div>
              <div className="font-medium text-slate-800">{c.name}</div>
              {(c.address || c.contactInfo) && (
                <div className="mt-0.5 text-xs text-slate-600">{[c.address, c.contactInfo].filter(Boolean).join(' · ')}</div>
              )}
            </div>
            <div className="flex items-center gap-3">
              <StatusPill active={c.isActive} />
              <span aria-hidden className="text-slate-300">→</span>
            </div>
          </Link>
        ))}
        {companies.isPending && <div className="px-4 py-6 text-center text-sm text-slate-600">{t('companies_loading')}</div>}
        {companies.isSuccess && companies.data.length === 0 && <div className="px-4 py-6 text-center text-sm text-slate-600">{t('companies_empty')}</div>}
        {companies.isSuccess && companies.data.length > 0 && shown.length === 0 && (
          <div className="px-4 py-6 text-center text-sm text-slate-600">{t('companies_noMatch')}</div>
        )}
      </Card>
    </div>
  );
}
