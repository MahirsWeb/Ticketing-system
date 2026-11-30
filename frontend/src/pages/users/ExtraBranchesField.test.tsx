import { useState } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { ExtraBranchesField } from './ExtraBranchesField';
import { UserEditForm } from './UserEditForm';
import { usersApi } from '../../api/users';
import type { UserBranchInput, UserListItemDto } from '../../types';

vi.mock('../../api/users', () => ({ usersApi: { updateUser: vi.fn() } }));
vi.mock('../../api/lookupQueries', () => ({
  useCompanies: () => ({ data: [] }),
  useDepartments: () => ({ data: DEPARTMENTS }),
  // Branch C has two sub-branches, the others none.
  useSubBranches: (departmentId: string, options?: { enabled?: boolean }) => ({
    data: departmentId === 'c' && (options?.enabled ?? true) ? [{ id: 'c1', name: 'Centar' }, { id: 'c2', name: 'Ilidža' }] : [],
  }),
}));

const DEPARTMENTS = [
  { id: 'a', name: 'Sarajevo', email: 'a@firma.test' },
  { id: 'b', name: 'Mostar', email: 'b@firma.test' },
  { id: 'c', name: 'Tuzla', email: 'c@firma.test' },
];

function Field({ start = [] as UserBranchInput[], main = 'a', seen }: { start?: UserBranchInput[]; main?: string; seen?: (v: UserBranchInput[]) => void }) {
  const [value, setValue] = useState(start);
  return (
    <ExtraBranchesField
      departments={DEPARTMENTS}
      mainDepartmentId={main}
      value={value}
      onChange={(next) => {
        seen?.(next);
        setValue(next);
      }}
    />
  );
}

describe('the other branches of an employee', () => {
  it('offers every branch except the main one', () => {
    render(<Field />);

    expect(screen.getAllByRole('checkbox').map((c) => (c as HTMLInputElement).parentElement?.textContent)).toEqual(['Mostar', 'Tuzla']);
  });

  it('ticks and unticks a branch', async () => {
    const user = userEvent.setup();
    const seen = vi.fn();
    render(<Field seen={seen} />);

    await user.click(screen.getByRole('checkbox', { name: 'Mostar' }));
    expect(seen).toHaveBeenLastCalledWith([{ departmentId: 'b' }]);
    await user.click(screen.getByRole('checkbox', { name: 'Mostar' }));
    expect(seen).toHaveBeenLastCalledWith([]);
  });

  it('asks for the sub-branch only of a branch that has some, once it is ticked', async () => {
    const user = userEvent.setup();
    const seen = vi.fn();
    render(<Field seen={seen} />);
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument();

    await user.click(screen.getByRole('checkbox', { name: 'Mostar' }));
    expect(screen.queryByRole('combobox')).not.toBeInTheDocument(); // none in Mostar
    await user.click(screen.getByRole('checkbox', { name: 'Tuzla' }));
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Sub-branch in Tuzla' }), 'c2');

    expect(seen).toHaveBeenLastCalledWith([{ departmentId: 'b' }, { departmentId: 'c', subBranchId: 'c2' }]);
  });
});

describe('the form that changes an account, for an employee', () => {
  const employee: UserListItemDto = {
    id: 'e1', firstName: 'Amra', lastName: 'Agent', email: 'amra@firma.test', role: 'Employee', companyId: null, companyName: null, phoneNumber: null, isActive: true,
    emailConfirmed: true, createdAtUtc: '2026-01-05T10:00:00Z', departmentId: 'a', departmentName: 'Sarajevo', subBranchId: null, subBranchName: null,
    profilePictureUrl: null, lastLoginAtUtc: null,
    extraBranches: [{ departmentId: 'b', departmentName: 'Mostar', subBranchId: null, subBranchName: null }],
  };

  beforeEach(() => vi.mocked(usersApi.updateUser).mockReset().mockResolvedValue(undefined as never));

  it('starts from the other branches the person has, and sends them as they are when nothing is changed', async () => {
    const user = userEvent.setup();
    const onSaved = vi.fn();
    render(<UserEditForm user={employee} onSaved={onSaved} onCancel={() => {}} />);

    expect(screen.getByRole('checkbox', { name: 'Mostar' })).toBeChecked();
    expect(screen.getByRole('checkbox', { name: 'Tuzla' })).not.toBeChecked();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(usersApi.updateUser).toHaveBeenCalled());
    expect(vi.mocked(usersApi.updateUser).mock.calls[0][1]).toMatchObject({ role: 'Employee', departmentId: 'a', extraBranches: [{ departmentId: 'b', subBranchId: undefined }] });
    expect(onSaved).toHaveBeenCalled();
  });

  it('sends an empty list when every other branch is taken away, and the new one when one is added', async () => {
    const user = userEvent.setup();
    render(<UserEditForm user={employee} onSaved={() => {}} onCancel={() => {}} />);

    await user.click(screen.getByRole('checkbox', { name: 'Mostar' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(usersApi.updateUser).toHaveBeenCalledTimes(1));
    expect(vi.mocked(usersApi.updateUser).mock.calls[0][1].extraBranches).toEqual([]);

    await user.click(screen.getByRole('checkbox', { name: 'Tuzla' }));
    await user.selectOptions(await screen.findByRole('combobox', { name: 'Sub-branch in Tuzla' }), 'c1');
    await user.click(screen.getByRole('button', { name: 'Save' }));
    await waitFor(() => expect(usersApi.updateUser).toHaveBeenCalledTimes(2));
    expect(vi.mocked(usersApi.updateUser).mock.calls[1][1].extraBranches).toEqual([{ departmentId: 'c', subBranchId: 'c1' }]);
  });

  it('lets go of a branch that becomes the main one, so it is never both', async () => {
    const user = userEvent.setup();
    render(<UserEditForm user={employee} onSaved={() => {}} onCancel={() => {}} />);

    await user.selectOptions(screen.getByLabelText('Branch'), 'b'); // Mostar becomes the main branch
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(usersApi.updateUser).toHaveBeenCalled());
    expect(vi.mocked(usersApi.updateUser).mock.calls[0][1]).toMatchObject({ departmentId: 'b', extraBranches: [] });
  });

  it('does not say anything about other branches for an account that is not an employee', async () => {
    const user = userEvent.setup();
    render(<UserEditForm user={{ ...employee, role: 'Admin', departmentId: null, departmentName: null, extraBranches: null }} onSaved={() => {}} onCancel={() => {}} />);

    expect(screen.queryByRole('checkbox', { name: 'Mostar' })).not.toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(usersApi.updateUser).toHaveBeenCalled());
    expect(vi.mocked(usersApi.updateUser).mock.calls[0][1].extraBranches).toBeUndefined();
  });
});
