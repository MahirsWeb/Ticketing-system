import { useState } from 'react';
import { format } from 'date-fns';
import { ticketsApi } from '../../api/tickets';
import { useHelpTopics, useTicketCategories } from '../../api/lookupQueries';
import { Button, ErrorText, Field, Input, Label } from '../../components/ui';
import { DateInput } from '../../components/DateInput';
import { Modal } from '../../components/Modal';
import { RichTextEditor } from '../../components/RichTextEditor';
import { isBlankHtml } from '../../lib/htmlText';
import { messageOf } from '../../lib/messageOf';
import type { TicketDetailDto, TicketPriority } from '../../types';
import { useLanguage } from '../../i18n/LanguageContext';
import type { TranslationKey } from '../../i18n/translations';
import { SelectField } from './ticketFields';
import { PRIORITIES, dueDateToUtc } from './ticketOptions';

/**
 * Correcting a ticket (staff). The title and the description are the client's words and can be set right; what staff set when they opened it (the priority,
 * the due date, the help topic, the category) can be changed too, once it is opened. Only what was changed is sent, and the server writes what changed in the
 * ticket's activity, so everybody who reads the ticket sees that it was corrected, by whom and how.
 */
export function EditTicketDialog({ ticket, onSaved, onClose }: { ticket: TicketDetailDto; onSaved: (t: TicketDetailDto) => void; onClose: () => void }) {
  const { t } = useLanguage();
  const opened = ticket.status !== 'New';
  const topics = useHelpTopics();
  const categories = useTicketCategories();

  const startDue = ticket.dueDateUtc ? format(new Date(ticket.dueDateUtc), 'yyyy-MM-dd') : '';
  const [title, setTitle] = useState(ticket.title);
  const [description, setDescription] = useState(ticket.description);
  const [priority, setPriority] = useState<TicketPriority>((ticket.priority as TicketPriority | null) ?? 'Medium');
  const [dueDate, setDueDate] = useState(startDue);
  const [helpTopicId, setHelpTopicId] = useState(ticket.helpTopicId ?? '');
  const [categoryId, setCategoryId] = useState(ticket.categoryId ?? '');
  const [error, setError] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);

  async function save(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    if (!title.trim() || isBlankHtml(description)) {
      setError(t('editticket_required'));
      return;
    }
    setSaving(true);
    try {
      const updated = await ticketsApi.update(ticket.id, {
        title: title.trim(),
        description,
        priority: opened && priority !== ticket.priority ? priority : undefined,
        dueDateUtc: opened && dueDate && dueDate !== startDue ? dueDateToUtc(dueDate) : undefined,
        helpTopicId: helpTopicId && helpTopicId !== (ticket.helpTopicId ?? '') ? helpTopicId : undefined,
        categoryId: categoryId && categoryId !== (ticket.categoryId ?? '') ? categoryId : undefined,
      });
      onSaved(updated);
      onClose();
    } catch (err) {
      setError(messageOf(err, t('editticket_fail')));
      setSaving(false);
    }
  }

  return (
    <Modal title={t('detail_edit')} onClose={onClose} maxWidth="max-w-2xl" scroll>
      <form onSubmit={save} className="space-y-4">
        <Field>
          <Label>{t('table_title')}</Label>
          <Input maxLength={300} value={title} onChange={(e) => setTitle(e.target.value)} />
        </Field>
        <div>
          <Label>{t('editticket_description')}</Label>
          <RichTextEditor value={description} onChange={setDescription} ariaLabel={t('editticket_description')} placeholder="" />
        </div>
        {opened && (
          <div className="grid grid-cols-1 gap-4 sm:grid-cols-2">
            <SelectField
              label={t('table_priority')}
              value={priority}
              onChange={(v) => setPriority(v as TicketPriority)}
              options={PRIORITIES.map((p) => ({ value: p, label: t(`priority_${p}` as TranslationKey) }))}
            />
            <Field>
              <Label>{t('ticketFields_dueDate')}</Label>
              <DateInput label={t('ticketFields_dueDate')} value={dueDate} onChange={setDueDate} />
            </Field>
            <SelectField label={t('detail_helpTopic')} value={helpTopicId} onChange={setHelpTopicId} options={(topics.data ?? []).map((x) => ({ value: x.id, label: x.name }))} />
            <SelectField
              label={t('detail_category')}
              value={categoryId}
              onChange={setCategoryId}
              placeholder={t('form_noCategory')}
              options={(categories.data ?? []).map((c) => ({ value: c.id, label: c.name }))}
            />
          </div>
        )}
        <p className="text-xs text-slate-600">{t('editticket_hint')}</p>
        <ErrorText>{error}</ErrorText>
        <div className="flex gap-2">
          <Button type="submit" disabled={saving}>
            {saving ? t('common_saving') : t('common_save')}
          </Button>
          <Button type="button" variant="secondary" onClick={onClose}>
            {t('common_cancel')}
          </Button>
        </div>
      </form>
    </Modal>
  );
}
