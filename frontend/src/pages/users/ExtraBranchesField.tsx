import { useSubBranches } from '../../api/lookupQueries';
import { Select } from '../../components/ui';
import type { UserBranchInput } from '../../types';
import { useLanguage } from '../../i18n/LanguageContext';

interface Department {
  id: string;
  name: string;
}

/**
 * The other branches an employee works in, besides their main one: a tick for each, and for a branch that has sub-branches the person's sub-branch in it.
 * The employee sees and works the tickets of all of them. The main branch is not offered here (it is chosen above), so it can never be both.
 */
export function ExtraBranchesField({
  departments,
  mainDepartmentId,
  value,
  onChange,
}: {
  departments: Department[];
  mainDepartmentId: string;
  value: UserBranchInput[];
  onChange: (next: UserBranchInput[]) => void;
}) {
  const { t } = useLanguage();
  const others = departments.filter((d) => d.id !== mainDepartmentId);
  if (others.length === 0) return null;

  return (
    <fieldset className="sm:col-span-2">
      <legend className="mb-1 text-sm font-medium text-slate-700">{t('branches_other')}</legend>
      <p className="mb-2 text-xs text-slate-600">{t('branches_otherHint')}</p>
      <div className="flex flex-col gap-2">
        {others.map((d) => (
          <ExtraBranchRow
            key={d.id}
            department={d}
            entry={value.find((v) => v.departmentId === d.id)}
            onToggle={(on) => onChange(on ? [...value, { departmentId: d.id }] : value.filter((v) => v.departmentId !== d.id))}
            onSubBranch={(subBranchId) => onChange(value.map((v) => (v.departmentId === d.id ? { ...v, subBranchId: subBranchId || undefined } : v)))}
          />
        ))}
      </div>
    </fieldset>
  );
}

function ExtraBranchRow({
  department,
  entry,
  onToggle,
  onSubBranch,
}: {
  department: Department;
  entry: UserBranchInput | undefined;
  onToggle: (on: boolean) => void;
  onSubBranch: (subBranchId: string) => void;
}) {
  const { t } = useLanguage();
  // Asked for only once the branch is ticked, and kept per branch by the shared cache.
  const { data: subBranches = [] } = useSubBranches(department.id, { enabled: !!entry });

  return (
    <div className="flex flex-wrap items-center gap-3">
      <label className="flex items-center gap-2 text-sm text-slate-800">
        <input type="checkbox" checked={!!entry} onChange={(e) => onToggle(e.target.checked)} />
        {department.name}
      </label>
      {entry && subBranches.length > 0 && (
        <div className="w-56">
          <Select aria-label={t('branches_subAria', { name: department.name })} value={entry.subBranchId ?? ''} onChange={(e) => onSubBranch(e.target.value)}>
            <option value="">{t('transfer_subOption')}</option>
            {subBranches.map((s) => (
              <option key={s.id} value={s.id}>
                {s.name}
              </option>
            ))}
          </Select>
        </div>
      )}
    </div>
  );
}
