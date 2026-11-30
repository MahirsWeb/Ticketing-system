import type { UserRole } from '../types';

/**
 * A person as the screens name them where somebody chooses a person to put on a ticket. An administrator can do everything an employee can, so they
 * are in those lists too, and marked ("Sadina Šabanović (Admin)"), the same way the server writes them in the feed of a ticket.
 */
export function personName(person: { firstName: string; lastName: string; role?: UserRole }): string {
  const name = `${person.firstName} ${person.lastName}`;
  return person.role === 'Admin' ? `${name} (Admin)` : name;
}

/** The branches a person works in: the main one, then the others they were added to. */
export function branchIdsOf(person: { departmentId: string | null; extraBranches?: { departmentId: string }[] | null }): string[] {
  return [...(person.departmentId ? [person.departmentId] : []), ...(person.extraBranches ?? []).map((b) => b.departmentId)];
}

/** The person's sub-branch in one of their branches (null when the branch has none, or they are not in it). */
export function subBranchIn(
  person: { departmentId: string | null; subBranchId: string | null; extraBranches?: { departmentId: string; subBranchId: string | null }[] | null },
  departmentId: string
): string | null {
  if (person.departmentId === departmentId) return person.subBranchId;
  return (person.extraBranches ?? []).find((b) => b.departmentId === departmentId)?.subBranchId ?? null;
}
