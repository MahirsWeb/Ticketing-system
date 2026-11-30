import { installFakeHttp, refuse } from './fakeHttp';

/**
 * A stand-in for the part of the server that the tasks page talks to, kept in memory and answering at the level of HTTP (what `apiClient`
 * is asked), so that a test says what a person does and what the server answers, and does not depend on how the page loads or refreshes
 * its lists. The rules the real server has, and the page has to live with, are here too: a task's status comes from its work sessions (none:
 * pending, one running: in progress, all ended: done), and only the person who has a task can start its timer.
 *
 * The test file must mock `../api/client` for this to take effect (`get`, `post` and `patch`).
 */

export interface FakePerson {
  id: string;
  firstName: string;
  lastName: string;
  role: 'Employee' | 'Admin';
  isActive: boolean;
  departmentId: string | null;
  departmentName: string | null;
}

export interface FakeSession {
  id: string;
  userId: string;
  userName: string;
  startedAtUtc: string;
  endedAtUtc: string | null;
}

export interface FakeTask {
  id: string;
  title: string;
  description: string;
  departmentId: string;
  departmentName: string;
  createdByUserId: string;
  createdByName: string;
  assignedByUserId: string;
  assignedByName: string;
  assignedToUserId: string;
  assignedToName: string;
  createdAt: string;
  history: { assignedByUserId: string; assignedByName: string; assignedToUserId: string; assignedToName: string; assignedAtUtc: string }[];
  sessions: FakeSession[];
}

export interface TasksState {
  tasks: FakeTask[];
  people: FakePerson[];
  departments: { id: string; name: string; email: string; isActive: boolean }[];
  /** The person who is signed in: the one who creates, and who the server takes for the one who assigns. */
  me: { id: string; name: string };
}

export const person = (id: string, first: string, last: string, departmentId: string | null, departmentName: string | null): FakePerson => ({
  id, firstName: first, lastName: last, role: 'Employee', isActive: true, departmentId, departmentName,
});

export function newTasksState(): TasksState {
  return {
    tasks: [],
    people: [
      person('u1', 'Amra', 'Ahmetović', 'd1', 'Sarajevo'),
      person('u2', 'Bego', 'Begić', 'd1', 'Sarajevo'),
      person('u3', 'Dino', 'Dinić', 'd2', 'Mostar'),
    ],
    departments: [
      { id: 'd1', name: 'Sarajevo', email: 's@firma.test', isActive: true },
      { id: 'd2', name: 'Mostar', email: 'm@firma.test', isActive: true },
    ],
    me: { id: 'u1', name: 'Amra Ahmetović' },
  };
}

/** A task as the server keeps it: `by` is who handed it out, `to` who has it; `sessions` say what has been done on it. */
export function makeTask(
  id: string,
  title: string,
  options: { to?: string; toName?: string; by?: string; byName?: string; department?: [string, string]; sessions?: [string, string | null][]; description?: string } = {}
): FakeTask {
  const to = options.to ?? 'u1';
  const toName = options.toName ?? 'Amra Ahmetović';
  const by = options.by ?? 'u2';
  const byName = options.byName ?? 'Bego Begić';
  const [departmentId, departmentName] = options.department ?? ['d1', 'Sarajevo'];
  return {
    id, title, description: options.description ?? `Opis zadatka ${title}`, departmentId, departmentName,
    createdByUserId: by, createdByName: byName, assignedByUserId: by, assignedByName: byName, assignedToUserId: to, assignedToName: toName,
    createdAt: new Date(2026, 5, 1, 8).toISOString(),
    history: [{ assignedByUserId: by, assignedByName: byName, assignedToUserId: to, assignedToName: toName, assignedAtUtc: new Date(2026, 5, 1, 8).toISOString() }],
    sessions: (options.sessions ?? []).map(([start, end], i) => ({ id: `${id}-s${i}`, userId: to, userName: toName, startedAtUtc: start, endedAtUtc: end })),
  };
}

const statusOf = (t: FakeTask) => (t.sessions.length === 0 ? 'Pending' : t.sessions.some((s) => s.endedAtUtc === null) ? 'InProgress' : 'Done');
const firstStart = (t: FakeTask) => t.sessions[0]?.startedAtUtc ?? null;
const lastEnd = (t: FakeTask) => (t.sessions.length === 0 || t.sessions.some((s) => s.endedAtUtc === null) ? null : t.sessions[t.sessions.length - 1].endedAtUtc);
const asListItem = (t: FakeTask) => {
  const { description: _d, history: _h, sessions: _s, ...rest } = t;
  return { ...rest, status: statusOf(t), startedAtUtc: firstStart(t), endedAtUtc: lastEnd(t) };
};
const asDetail = (t: FakeTask) => ({ ...t, status: statusOf(t), startedAtUtc: firstStart(t), endedAtUtc: lastEnd(t) });

export function installTasksBackend(state: TasksState = newTasksState()) {
  let next = 100;
  let tick = 0;

  const find = (id: string) => state.tasks.find((t) => t.id === id) ?? refuse(404, { message: 'Task not found.' });
  const now = () => new Date(2026, 5, 20, 10, 0, tick++).toISOString();

  function handle(method: string, url: string, body: any, params: any): unknown {
    if (method === 'GET' && url === '/api/departments') return state.departments.filter((d) => d.isActive);
    if (method === 'GET' && url === '/api/users') {
      return state.people.filter((p) => (!params?.role || p.role === params.role) && (!params?.departmentId || p.departmentId === params.departmentId));
    }
    if (method === 'GET' && url === '/api/work-tasks') {
      return state.tasks
        .filter((t) => (!params?.departmentId || t.departmentId === params.departmentId) && (!params?.assignedToUserId || t.assignedToUserId === params.assignedToUserId) && (!params?.status || statusOf(t) === params.status))
        .map(asListItem);
    }
    if (method === 'POST' && url === '/api/work-tasks') {
      const assignee = state.people.find((p) => p.id === body.assignedToUserId) ?? refuse(400, { message: 'That person cannot be given a task.' });
      if (!String(body.title).trim()) refuse(400, { message: 'A task needs a title.' });
      // An administrator has no branch: the task goes into the one that was named.
      const branch = assignee.departmentId
        ? ([assignee.departmentId, assignee.departmentName ?? ''] as [string, string])
        : (() => {
            const named = state.departments.find((d) => d.id === body.departmentId) ?? refuse(400, { message: 'Choose the branch the task belongs to.' });
            return [named.id, named.name] as [string, string];
          })();
      const task = makeTask(`n${next++}`, body.title, {
        to: assignee.id, toName: `${assignee.firstName} ${assignee.lastName}`, by: state.me.id, byName: state.me.name,
        department: branch, description: body.description,
      });
      state.tasks.push(task);
      return asDetail(task);
    }
    const m = url.match(/^\/api\/work-tasks\/([^/]+)(?:\/(reassign|time|start|stop))?$/);
    if (m) {
      const task = find(m[1]);
      const action = m[2];
      if (method === 'GET' && !action) return asDetail(task);
      if (method === 'POST' && action === 'reassign') {
        const to = state.people.find((p) => p.id === body.assignedToUserId) ?? refuse(400, { message: 'That person cannot be given a task.' });
        task.assignedToUserId = to.id;
        task.assignedToName = `${to.firstName} ${to.lastName}`;
        task.assignedByUserId = state.me.id;
        task.assignedByName = state.me.name;
        task.history.push({ assignedByUserId: state.me.id, assignedByName: state.me.name, assignedToUserId: to.id, assignedToName: task.assignedToName, assignedAtUtc: now() });
        return asDetail(task);
      }
      if (method === 'POST' && action === 'start') {
        if (task.assignedToUserId !== state.me.id) refuse(403, { message: 'Only the person who has the task can start its timer.' });
        if (task.sessions.some((s) => s.endedAtUtc === null)) refuse(400, { message: 'The timer is already running.' });
        task.sessions.push({ id: `${task.id}-s${task.sessions.length}`, userId: state.me.id, userName: state.me.name, startedAtUtc: now(), endedAtUtc: null });
        return asDetail(task);
      }
      if (method === 'POST' && action === 'stop') {
        const running = task.sessions.find((s) => s.endedAtUtc === null) ?? refuse(400, { message: 'The timer is not running.' });
        running.endedAtUtc = now();
        return asDetail(task);
      }
      if (method === 'PATCH' && action === 'time') {
        const latest = task.sessions[task.sessions.length - 1] ?? refuse(400, { message: 'No work has been logged on this task yet.' });
        if (body.endedAtUtc && body.startedAtUtc && body.endedAtUtc < body.startedAtUtc) refuse(400, { message: 'The end cannot be before the start.' });
        latest.startedAtUtc = body.startedAtUtc ?? latest.startedAtUtc;
        latest.endedAtUtc = body.endedAtUtc;
        return asDetail(task);
      }
    }
    return refuse(404, { message: `The stand-in server has no ${method} ${url}.` });
  }

  return { state, ...installFakeHttp(handle) };
}
