import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { screen, waitFor } from '@testing-library/react';
import { renderWithQuery } from '../test/renderWithQuery';
import { useAssignable } from './userQueries';
import { queryClient } from './queryClient';
import { apiClient } from './client';
import { useAuthStore } from '../store/authStore';
import { personName } from '../lib/personName';

vi.mock('./client', () => ({ apiClient: { get: vi.fn(), post: vi.fn() } }));

const get = vi.mocked(apiClient.get);

const employee = { id: 'e1', firstName: 'Amra', lastName: 'Agent', role: 'Employee', isActive: true };
const admin = { id: 'a1', firstName: 'Sadina', lastName: 'Šabanović', role: 'Admin', isActive: true };
const inactiveAdmin = { id: 'a2', firstName: 'Stari', lastName: 'Admin', role: 'Admin', isActive: false };

function People() {
  const q = useAssignable({ departmentId: 'd1' });
  return <p data-testid="people">{q.data ? q.data.map(personName).join(' | ') : 'loading'}</p>;
}

const as = (role: 'Admin' | 'Employee') => useAuthStore.setState({ accessToken: 't', user: { id: 'me', role, firstName: 'Ko', lastName: 'Gleda' } as never });

describe('the people a ticket can be given to', () => {
  beforeEach(() => {
    queryClient.clear();
    get.mockReset().mockImplementation(async (_url, config) => {
      const role = (config as { params?: { role?: string } } | undefined)?.params?.role;
      return { data: role === 'Admin' ? [admin, inactiveAdmin] : [employee] };
    });
  });
  afterEach(() => queryClient.clear());

  it('are, for an administrator, the employees and the administrators, who are marked as such', async () => {
    as('Admin');
    renderWithQuery(<People />);

    await waitFor(() => expect(screen.getByTestId('people')).toHaveTextContent('Amra Agent | Sadina Šabanović (Admin)'));
    expect(screen.getByTestId('people')).not.toHaveTextContent('Stari'); // an account that is switched off is not offered
  });

  it('are the employees only for an employee, who is not shown the administrators (and does not ask for them)', async () => {
    as('Employee');
    renderWithQuery(<People />);

    await waitFor(() => expect(screen.getByTestId('people')).toHaveTextContent('Amra Agent'));
    expect(screen.getByTestId('people')).not.toHaveTextContent('Admin');
    expect(get.mock.calls.some((c) => (c[1] as { params?: { role?: string } } | undefined)?.params?.role === 'Admin')).toBe(false);
  });
});

describe('a person as a list names them', () => {
  it('marks an administrator and nobody else', () => {
    expect(personName({ firstName: 'Sadina', lastName: 'Šabanović', role: 'Admin' })).toBe('Sadina Šabanović (Admin)');
    expect(personName({ firstName: 'Amra', lastName: 'Agent', role: 'Employee' })).toBe('Amra Agent');
    expect(personName({ firstName: 'Amra', lastName: 'Agent' })).toBe('Amra Agent');
  });
});
