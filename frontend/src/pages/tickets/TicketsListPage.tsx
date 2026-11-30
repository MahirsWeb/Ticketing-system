import { Link } from 'react-router-dom';
import { useTicketList } from '../../api/ticketQueries';
import { Button, Card, ErrorText, Spinner } from '../../components/ui';
import { useAuthStore } from '../../store/authStore';
import { PAGE_SIZE, rangeLabel, TABS } from './ticketListAddress';
import type { TranslationKey } from '../../i18n/translations';
import { TicketFilterBar } from './TicketFilterBar';
import { Pager } from '../../components/Pager';
import { Tabs } from '../../components/Tabs';
import { TicketsTable } from './TicketsTable';
import { useTicketListFilters } from './useTicketListFilters';
import { useLanguage } from '../../i18n/LanguageContext';

export default function TicketsListPage() {
  const { t } = useLanguage();
  const user = useAuthStore((s) => s.user);
  const isAdmin = user?.role === 'Admin';
  const isEmployee = user?.role === 'Employee';
  const isStaff = isAdmin || isEmployee;
  const filters = useTicketListFilters({ userId: user?.id, isStaff });

  // Each combination of filters is a list of its own: the answer to an earlier one can never be shown as the answer to the current one.
  const { data: loaded, isPending, isError } = useTicketList(filters.params);
  const totalCount = loaded?.totalCount ?? 0;
  const totalPages = Math.max(1, Math.ceil(totalCount / PAGE_SIZE));
  // A count is only said when it is known: not while the list is on its way, and not when it could not be had.
  const countText = isPending
    ? t('ticket_loading')
    : isError
      ? ''
      : t(totalCount === 1 ? 'list_count1' : 'list_countN', { count: totalCount, range: rangeLabel(filters.createdFrom, filters.createdTo, t) });

  const tabs = TABS.map((tb) => ({ key: tb.key, label: t(`tab_${tb.key}` as TranslationKey) }));

  return (
    <div>
      <div className="mb-4 flex items-center justify-between">
        <h1 className="text-xl font-bold text-slate-900">{user?.role === 'Client' ? t('nav_myTickets') : t('nav_tickets')}</h1>
        {user?.role === 'Client' && (
          <Link to="/tickets/new">
            <Button>{t('ticket_submit')}</Button>
          </Link>
        )}
        {isStaff && (
          <Link to="/tickets/new-on-behalf">
            <Button>{t('ticket_new')}</Button>
          </Link>
        )}
      </div>

      <Tabs label={t('ticket_groupsLabel')} tabs={tabs} active={filters.activeTab} onSelect={filters.selectTab} className="mb-4" />
      <TicketFilterBar filters={filters} isAdmin={isAdmin} isEmployee={isEmployee} />

      {isError && <ErrorText>{t('ticket_loadError')}</ErrorText>}
      <p className="mb-2 px-1 text-xs text-slate-600" role="status">
        {countText}
      </p>

      <Card className="overflow-hidden">
        {isPending ? (
          <div className="flex justify-center py-10">
            <Spinner className="h-6 w-6 text-blue-700" />
          </div>
        ) : (
          <TicketsTable
            items={loaded?.items ?? []}
            isStaff={isStaff}
            closedList={filters.activeTab === 'closed'}
            sortBy={filters.sortBy}
            sortDir={filters.sortDir}
            onSort={filters.sortByColumn}
            // More tickets than are on this page, and none shown: the address is for a page after the last, not for a list with nothing in it.
            emptyText={totalCount > 0 ? t('ticket_emptyPage') : t('ticket_emptyNone')}
          />
        )}
      </Card>

      <Pager page={filters.page} totalPages={totalPages} onPage={(p) => filters.update({ page: String(p) })} />
    </div>
  );
}
