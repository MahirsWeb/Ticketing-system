import { useDepartments } from '../../api/lookupQueries';
import { ErrorText, Select } from '../../components/ui';
import { useLanguage } from '../../i18n/LanguageContext';

/** What the tasks are narrowed by: an administrator also chooses a branch; everybody can ask for their own tasks only (which is how the page begins). */
export function TaskFilters({
  isAdmin,
  departmentId,
  onDepartment,
  mineOnly,
  onMineOnly,
}: {
  isAdmin: boolean;
  departmentId: string;
  onDepartment: (id: string) => void;
  mineOnly: boolean;
  onMineOnly: (mineOnly: boolean) => void;
}) {
  const { t } = useLanguage();
  const departments = useDepartments({ enabled: isAdmin });
  return (
    <div className="flex flex-wrap items-center gap-2">
      {isAdmin && (
        <div className="w-56">
          <Select aria-label={t('filter_branchAria')} value={departmentId} onChange={(e) => onDepartment(e.target.value)}>
            <option value="">{t('filter_allBranches')}</option>
            {(departments.data ?? []).map((d) => (
              <option key={d.id} value={d.id}>
                {d.name}
              </option>
            ))}
          </Select>
        </div>
      )}
      <label className="flex items-center gap-2 text-sm text-slate-600">
        <input type="checkbox" checked={mineOnly} onChange={(e) => onMineOnly(e.target.checked)} />
        {t('task_mineOnly')}
      </label>
      {departments.isError && <ErrorText>{t('filter_branchesLoadError')}</ErrorText>}
    </div>
  );
}
