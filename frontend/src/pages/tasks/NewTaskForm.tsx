import { useMemo, useState } from 'react';
import { useAssignable } from '../../api/userQueries';
import { useDepartments } from '../../api/lookupQueries';
import { personName } from '../../lib/personName';
import { workTasksApi } from '../../api/workTasks';
import { messageOf } from '../../lib/messageOf';
import { useAuthStore } from '../../store/authStore';
import type { UserListItemDto } from '../../types';
import { Button, Card, ErrorText, Field, Input, Label, Select, SuccessText, Textarea } from '../../components/ui';
import { useLanguage } from '../../i18n/LanguageContext';

/**
 * The form for a new task. An administrator can give it to anybody; an employee to a colleague of their own branch, or to themselves.
 * The lists the page shows are asked again by the API layer when a task is made.
 */
export function NewTaskForm({ isAdmin }: { isAdmin: boolean }) {
  const { t } = useLanguage();
  const user = useAuthStore((s) => s.user);
  const branchId = isAdmin ? undefined : (user?.departmentId ?? undefined);
  // An employee who is in no branch has nobody to choose from, and the server is not asked.
  const inNoBranch = !isAdmin && !branchId;
  // The staff of the branch; for an administrator everybody, the administrators too (an employee is not shown them, and may not give a task to one).
  const colleagues = useAssignable({ departmentId: branchId, enabled: !inNoBranch });
  const departments = useDepartments({ enabled: isAdmin });

  const [title, setTitle] = useState('');
  const [description, setDescription] = useState('');
  const [assignedToUserId, setAssignedToUserId] = useState('');
  const [departmentId, setDepartmentId] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [created, setCreated] = useState(false);
  const [loading, setLoading] = useState(false);

  const colleaguesByBranch = useMemo(() => {
    const groups = new Map<string, UserListItemDto[]>();
    for (const c of colleagues.data ?? []) {
      const key = c.role === 'Admin' ? t('role_Admin') : (c.departmentName ?? t('filter_noBranch'));
      if (!groups.has(key)) groups.set(key, []);
      groups.get(key)!.push(c);
    }
    return Array.from(groups.entries()).sort(([a], [b]) => a.localeCompare(b));
  }, [colleagues.data, t]);

  // An administrator belongs to no branch, so a task for one is put into a branch that is named.
  const toAnAdmin = (colleagues.data ?? []).some((c) => c.id === assignedToUserId && c.role === 'Admin');

  /** Writing anything new takes back "Task created.": it is about what was sent, not about what is being written. */
  const edit = <T,>(set: (value: T) => void) => (value: T) => {
    setCreated(false);
    set(value);
  };

  async function handleCreate(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    setCreated(false);
    const cleanTitle = title.trim();
    const cleanDescription = description.trim();
    if (!cleanTitle || !cleanDescription || !assignedToUserId) {
      setError(t('task_allRequired'));
      return;
    }
    if (toAnAdmin && !departmentId) {
      setError(t('task_chooseBranch'));
      return;
    }
    setLoading(true);
    try {
      await workTasksApi.create(cleanTitle, cleanDescription, assignedToUserId, toAnAdmin ? departmentId : undefined);
      setTitle('');
      setDescription('');
      setAssignedToUserId('');
      setDepartmentId('');
      setCreated(true);
    } catch (err) {
      setError(messageOf(err, t('task_createFail')));
    } finally {
      setLoading(false);
    }
  }

  return (
    <Card className="p-5">
      <h2 className="mb-4 text-sm font-bold uppercase tracking-wide text-slate-600">{t('task_newTitle')}</h2>
      <form onSubmit={handleCreate} className="grid grid-cols-1 gap-4 md:grid-cols-2">
        <Field>
          <Label>{t('task_title')}</Label>
          <Input value={title} maxLength={150} onChange={(e) => edit(setTitle)(e.target.value)} placeholder={t('task_titlePlaceholder')} />
        </Field>
        <Field>
          <Label>{t('form_assignTo')}</Label>
          <Select value={assignedToUserId} onChange={(e) => edit(setAssignedToUserId)(e.target.value)}>
            <option value="">{isAdmin ? t('task_chooseColleague') : t('task_chooseColleagueSelf')}</option>
            {colleaguesByBranch.map(([branchName, group]) => (
              <optgroup key={branchName} label={branchName}>
                {group.map((c) => (
                  <option key={c.id} value={c.id}>
                    {personName(c)}
                    {c.id === user?.id ? t('task_meSuffix') : ''}
                  </option>
                ))}
              </optgroup>
            ))}
          </Select>
          {inNoBranch && <p className="mt-1 text-xs text-slate-600">{t('task_noBranch')}</p>}
          {colleagues.isError && <ErrorText>{t('task_colleaguesFail')}</ErrorText>}
        </Field>
        {toAnAdmin && (
          <Field>
            <Label>{t('task_branchAria')}</Label>
            <Select aria-label={t('task_branchAria')} value={departmentId} onChange={(e) => edit(setDepartmentId)(e.target.value)}>
              <option value="">{t('newTicket_selectBranchOption')}</option>
              {(departments.data ?? []).map((d) => (
                <option key={d.id} value={d.id}>
                  {d.name}
                </option>
              ))}
            </Select>
            <p className="mt-1 text-xs text-slate-600">{t('task_branchHint')}</p>
          </Field>
        )}
        <Field className="md:col-span-2">
          <Label>{t('task_description')}</Label>
          <Textarea rows={3} value={description} onChange={(e) => edit(setDescription)(e.target.value)} placeholder={t('task_descriptionPlaceholder')} />
        </Field>
        <div className="md:col-span-2">
          <ErrorText>{error}</ErrorText>
          {created && <SuccessText>{t('task_created')}</SuccessText>}
          <Button type="submit" disabled={loading}>
            {loading ? t('onbehalf_creating') : t('task_createBtn')}
          </Button>
        </div>
      </form>
    </Card>
  );
}
