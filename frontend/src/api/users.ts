import { apiClient } from './client';
import { queryClient } from './queryClient';
import { userKeys } from './userKeys';
import type { ClientLookupResult, CompanyClientItem, CreatedUserResponse, UserBranchInput, UserListItemDto, UserPageDto, UserRole } from '../types';

/** A new account changes the lists on screen (and the totals in their tabs), so they are asked again. */
function accountMade<T>(request: Promise<T>): Promise<T> {
  return request.then((result) => {
    void queryClient.invalidateQueries({ queryKey: userKeys.all });
    return result;
  });
}

export interface NotificationPreference {
  /** A name of the kind of event, e.g. "NewResponse". */
  type: string;
  email: boolean;
}

export const usersApi = {
  /** The active clients of one company, whatever branch the person asking is in: what the second picker of the ticket form offers. */
  companyClientChoices: (companyId: string, signal?: AbortSignal) =>
    apiClient.get<CompanyClientItem[]>('/api/users/company-clients', { params: { companyId }, signal }).then((r) => r.data),

  lookupByEmail: (email: string, signal?: AbortSignal) =>
    apiClient.get<ClientLookupResult>('/api/users/lookup-by-email', { params: { email }, signal }).then((r) => r.data),

  createEmployee: (firstName: string, lastName: string, email: string, role: UserRole, departmentId?: string, subBranchId?: string, extraBranches?: UserBranchInput[]) =>
    accountMade(
      apiClient
        .post<CreatedUserResponse>('/api/users/employees', {
          firstName,
          lastName,
          email,
          role,
          departmentId: departmentId || null,
          subBranchId: subBranchId || null,
          extraBranches: extraBranches && extraBranches.length > 0 ? extraBranches : undefined,
        })
        .then((r) => r.data)
    ),

  createClient: (firstName: string, lastName: string, email: string, companyId: string) =>
    accountMade(apiClient.post<CreatedUserResponse>('/api/users/clients', { firstName, lastName, email, companyId }).then((r) => r.data)),

  regenerateTempPassword: (userId: string) =>
    apiClient.post<CreatedUserResponse>(`/api/users/${userId}/regenerate-temp-password`).then((r) => r.data),

  list: (params?: { role?: UserRole; companyId?: string; departmentId?: string; subBranchId?: string }) =>
    apiClient.get<UserListItemDto[]>('/api/users', { params }).then((r) => r.data),

  /** One page of clients or staff for the Users screen. Search matches names and company; email only when typed in full. */
  listPaged: (params: { group: 'clients' | 'staff'; search?: string; page: number; pageSize: number }, signal?: AbortSignal) =>
    apiClient.get<UserPageDto>('/api/users/paged', { params, signal }).then((r) => r.data),

  getById: (userId: string) => apiClient.get<UserListItemDto>(`/api/users/${userId}`).then((r) => r.data),

  updateUser: (
    userId: string,
    data: { firstName: string; lastName: string; role: UserRole; companyId?: string; departmentId?: string; subBranchId?: string; moveTickets?: boolean; extraBranches?: UserBranchInput[] }
  ) =>
    apiClient
      .put(`/api/users/${userId}`, {
        firstName: data.firstName,
        lastName: data.lastName,
        role: data.role,
        companyId: data.companyId || null,
        departmentId: data.departmentId || null,
        subBranchId: data.subBranchId || null,
        // Said whenever the form has them (an empty list takes them all away); left out, the server leaves the other branches as they are.
        extraBranches: data.extraBranches,
        // Only said when it is asked for: a ticket keeps the company it was written under unless the administrator wants the person's tickets to follow them.
        ...(data.moveTickets ? { moveTickets: true } : {}),
      })
      .then((r) => r.data),

  /** Everything the system holds about one person, as a JSON file (Admin only). */
  exportData: (userId: string) =>
    apiClient.get<Blob>(`/api/users/${userId}/export`, { responseType: 'blob' }).then((r) => r.data),

  /** Removes what identifies the person and keeps the history of the work. Cannot be undone (Admin only). */
  anonymize: (userId: string) => apiClient.post(`/api/users/${userId}/anonymize`).then((r) => r.data),

  setActive: (userId: string, isActive: boolean) =>
    apiClient.patch(`/api/users/${userId}/active`, { isActive }).then((r) => r.data),

  uploadProfilePicture: (userId: string, file: File) => {
    const form = new FormData();
    form.append('file', file);
    return apiClient
      .post<{ profilePictureUrl: string }>(`/api/users/${userId}/profile-picture`, form, {
        headers: { 'Content-Type': 'multipart/form-data' },
      })
      .then((r) => r.data);
  },

  setMyPhone: (phoneNumber: string) => apiClient.patch('/api/users/me/phone', { phoneNumber }).then((r) => r.data),

  /** The e-mails about tickets and tasks this person is sent (by their role), each on or off. */
  getMyNotificationPreferences: () => apiClient.get<NotificationPreference[]>('/api/users/me/notification-preferences').then((r) => r.data),

  setMyNotificationPreferences: (preferences: NotificationPreference[]) =>
    apiClient.put<NotificationPreference[]>('/api/users/me/notification-preferences', { preferences }).then((r) => r.data),

  /** Tells the server which language the person chose, so that the e-mails to them are written in it. */
  setMyLanguage: (language: string) => apiClient.put('/api/users/me/language', { language }).then((r) => r.data),

  skipPhonePrompt: () => apiClient.post('/api/users/me/skip-phone-prompt').then((r) => r.data),
};
