import { useState } from 'react';
import { format } from 'date-fns';
import type { TicketDetailDto } from '../../types';
import { ErrorText, Field, Label, Select } from '../../components/ui';
import { useAuthStore } from '../../store/authStore';
import { ConfirmDialog } from '../../components/ConfirmDialog';
import { WorkSessionForm } from './workTime/WorkSessionForm';
import { WorkSessionList } from './workTime/WorkSessionList';
import { useNow, useWorkTimeForm } from './workTime/useWorkTimeForm';
import { durationOf, formatDuration } from './workTime/workTimeModel';
import { useLanguage } from '../../i18n/LanguageContext';

/// A ticket's work log: any number of sessions (the morning and the afternoon are two). Everybody on the ticket (the person it is assigned to and the people
/// added as help) logs their own time and changes it; an administrator enters and changes anybody's.
export function WorkTimeEditor({ ticket, onChanged }: { ticket: TicketDetailDto; onChanged: (t: TicketDetailDto) => void }) {
  const { t } = useLanguage();
  const user = useAuthStore((s) => s.user);
  const isAdmin = user?.role === 'Admin';
  const onIt = ticket.assignees.some((a) => a.userId === user?.id);
  // Whose time the form enters: the person's own; an administrator chooses (their own if they are on the ticket, else the person it is assigned to).
  const [asked, setAsked] = useState('');
  const defaultWorker = onIt ? (user?.id ?? '') : (ticket.assignedToUserId ?? ticket.assignees[0]?.userId ?? '');
  const worker = isAdmin ? (ticket.assignees.some((a) => a.userId === asked) ? asked : defaultWorker) : (user?.id ?? '');
  const workerName = ticket.assignees.find((a) => a.userId === worker)?.name ?? null;
  const canLog = ticket.assignees.length > 0 && (isAdmin || onIt);
  const form = useWorkTimeForm(ticket.id, ticket.workSessions, onChanged, isAdmin ? worker : undefined);
  const now = useNow(ticket.workSessions.some((s) => !s.endedAtUtc));
  const total = ticket.workSessions.reduce((sum, s) => sum + durationOf(s, now), 0);
  const { toDelete } = form;

  return (
    <div className="rounded-lg border border-slate-100 bg-slate-50/60 p-3">
      <div className="mb-2 flex flex-wrap items-baseline justify-between gap-2">
        <div className="text-xs font-semibold uppercase tracking-wide text-slate-600">{t('worktime_title')}</div>
        {ticket.workSessions.length > 0 && <div className="text-xs font-medium text-slate-600">{t('worktime_total', { duration: formatDuration(total) })}</div>}
      </div>

      <WorkSessionList
        sessions={ticket.workSessions}
        now={now}
        saving={form.saving}
        onEnd={form.endNow}
        onEdit={form.beginEdit}
        onDelete={form.setToDelete}
        canChange={(s) => isAdmin || s.userId === user?.id}
      />

      {ticket.assignees.length === 0 ? (
        <p className="text-xs text-slate-600">{t('worktime_assignFirst')}</p>
      ) : canLog ? (
        <>
          {isAdmin && ticket.assignees.length > 1 && !form.editingId && (
            <Field>
              <Label>{t('worktime_whoseTime')}</Label>
              <div className="mb-2 w-64">
                <Select aria-label={t('worktime_whoseTime')} value={worker} onChange={(e) => setAsked(e.target.value)}>
                  {ticket.assignees.map((a) => (
                    <option key={a.userId} value={a.userId}>
                      {a.name}
                    </option>
                  ))}
                </Select>
              </div>
            </Field>
          )}
          <WorkSessionForm form={form} workerName={workerName} />
        </>
      ) : (
        <p className="text-xs text-slate-600">{t('worktime_notOnTicket')}</p>
      )}

      <ErrorText>{form.error}</ErrorText>

      {toDelete && (
        <ConfirmDialog
          title={t('worktime_deleteTitle')}
          message={t('worktime_deleteMsg', { name: toDelete.userName, when: format(new Date(toDelete.startedAtUtc), 'dd.MM.yyyy HH:mm') })}
          confirmLabel={t('common_delete')}
          danger
          onConfirm={() => form.deleteConfirmed(toDelete)}
          onCancel={() => form.setToDelete(null)}
        />
      )}
    </div>
  );
}
