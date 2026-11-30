import { useState } from 'react';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { render, screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { MemoryRouter, Route, Routes } from 'react-router-dom';
import { EditTicketDialog } from './EditTicketDialog';
import TicketDetailPage from './TicketDetailPage';
import { ticketsApi } from '../../api/tickets';
import { useAuthStore } from '../../store/authStore';
import { renderWithQuery } from '../../test/renderWithQuery';
import type { TicketDetailDto, TicketMessageDto, TicketWorkSessionDto } from '../../types';

vi.mock('../../api/tickets', () => ({
  ticketsApi: {
    getById: vi.fn(),
    update: vi.fn(),
    remove: vi.fn(),
    editMessage: vi.fn(),
    close: vi.fn(),
    addWorkSession: vi.fn(),
    updateWorkSession: vi.fn(),
    deleteWorkSession: vi.fn(),
    addMessage: vi.fn(),
  },
}));
vi.mock('../../api/lookupQueries', () => ({
  useHelpTopics: () => ({ data: [{ id: 'h1', name: 'Softver' }, { id: 'h2', name: 'Mreža' }] }),
  useTicketCategories: () => ({ data: [{ id: 'c1', name: 'Štampači' }] }),
}));
// The rich text editor needs a layout that the test page has not got; here it is a plain box that says what is typed into it (it has its own tests).
vi.mock('../../components/RichTextEditor', () => ({
  RichTextEditor: ({ value, onChange, ariaLabel }: { value: string; onChange: (html: string) => void; ariaLabel?: string }) => (
    <textarea aria-label={ariaLabel} value={value} onChange={(e) => onChange(e.target.value)} />
  ),
}));
// The rest of the page is not the subject here.
vi.mock('./OpenTicketForm', () => ({ OpenTicketForm: () => null }));
vi.mock('./TransferBranchForm', () => ({ TransferBranchForm: () => null }));
vi.mock('./TicketAssigneesPanel', () => ({ TicketAssigneesPanel: () => null }));
vi.mock('./WorkTimeEditor', () => ({ WorkTimeEditor: () => null }));
vi.mock('./KnowledgeBaseSearchPanel', () => ({ KnowledgeBaseSearchPanel: () => null }));
vi.mock('./ClientAiHelpPanel', () => ({ ClientAiHelpPanel: () => null }));
vi.mock('./TicketStatusActions', () => ({ TicketStatusActions: () => null }));
vi.mock('./CloseTicketForm', () => ({ CloseTicketForm: () => null }));
vi.mock('./TicketActivityFeed', () => ({ TicketActivityFeed: () => null }));

const as = (role: 'Admin' | 'Employee' | 'Client', id = 'u1') =>
  useAuthStore.setState({ accessToken: 't', user: { id, role, firstName: 'Ko', lastName: 'Gleda' } as never });

function ticket(extra: Partial<TicketDetailDto> = {}): TicketDetailDto {
  return {
    id: 't1', ticketNumber: '100001', title: 'Printer ne radi', description: '<p>Ne štampa</p>', status: 'InProgress', clientId: 'c', clientName: 'Klijent', companyId: 'co',
    companyName: 'Acme', createdAt: new Date(2026, 0, 5).toISOString(), attachments: [], messages: [], assignees: [], workSessions: [], priority: 'Medium', dueDateUtc: null,
    helpTopicId: 'h1', categoryId: null, ...extra,
  } as unknown as TicketDetailDto;
}

const message = (extra: Partial<TicketMessageDto> = {}): TicketMessageDto => ({
  id: 'm1', type: 'Response', bodyHtml: '<p>Zamijenite toner</p>', authorId: 'u1', authorName: 'Amra Agent', createdAt: new Date(2026, 0, 6, 9, 30).toISOString(),
  attachments: [], editedAtUtc: null, canEdit: false, ...extra,
});

beforeEach(() => {
  as('Employee');
  for (const fn of Object.values(ticketsApi)) (fn as ReturnType<typeof vi.fn>).mockReset();
});

// ---------------------------------------------------------------- correcting a reply

describe('correcting a reply in the activity of a ticket', () => {
  // The page tests below stand the feed in for nothing; here it is the subject.
  async function renderFeed(messages: TicketMessageDto[], onMessageChanged = vi.fn()) {
    const { TicketActivityFeed: Real } = await vi.importActual<typeof import('./TicketActivityFeed')>('./TicketActivityFeed');
    render(<Real ticket={ticket()} messages={messages} canReplyResponse canReplyInternal onMessageAdded={() => {}} onMessageChanged={onMessageChanged} />);
    return onMessageChanged;
  }

  it('offers the correction only for an entry the person may correct', async () => {
    await renderFeed([message({ id: 'mine', canEdit: true }), message({ id: 'theirs', authorName: 'Bego Begić', bodyHtml: '<p>tuđe</p>', canEdit: false })]);

    expect(screen.getAllByRole('button', { name: 'Edit' })).toHaveLength(1);
  });

  it('shows when the text was corrected', async () => {
    await renderFeed([message({ editedAtUtc: new Date(2026, 0, 7, 14, 5).toISOString() })]);

    expect(screen.getByText('edited 07.01.2026 14:05')).toBeInTheDocument();
  });

  it('puts the text in the editor, sends the corrected text, and hands the corrected entry back', async () => {
    const user = userEvent.setup();
    const corrected = message({ bodyHtml: '<p>Zamijenite toner (kod 123)</p>', editedAtUtc: new Date().toISOString(), canEdit: true });
    vi.mocked(ticketsApi.editMessage).mockResolvedValue(corrected);
    const onChanged = await renderFeed([message({ canEdit: true })]);

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    const editor = screen.getByLabelText('Text of the reply');
    expect(editor).toHaveValue('<p>Zamijenite toner</p>'); // the text as it is now
    await user.type(editor, ' (kod 123)');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(ticketsApi.editMessage).toHaveBeenCalledWith('t1', 'm1', expect.stringContaining('kod 123')));
    await waitFor(() => expect(onChanged).toHaveBeenCalledWith(corrected));
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument(); // the editor is closed again
  });

  it('says what the server said when it refuses, keeps what was typed, and can be given up', async () => {
    const user = userEvent.setup();
    vi.mocked(ticketsApi.editMessage).mockRejectedValue({ response: { data: { message: 'This ticket is closed. Reopen it to change a message.' } } });
    const onChanged = await renderFeed([message({ canEdit: true })]);

    await user.click(screen.getByRole('button', { name: 'Edit' }));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('This ticket is closed. Reopen it to change a message.')).toBeInTheDocument();
    expect(onChanged).not.toHaveBeenCalled();
    await user.click(screen.getByRole('button', { name: 'Cancel' }));
    expect(screen.queryByRole('button', { name: 'Save' })).not.toBeInTheDocument();
    expect(screen.getByText('Zamijenite toner')).toBeInTheDocument();
  });
});

// ---------------------------------------------------------------- correcting a ticket

describe('the dialog that corrects a ticket', () => {
  it('sends only what was changed', async () => {
    const user = userEvent.setup();
    vi.mocked(ticketsApi.update).mockResolvedValue(ticket({ title: 'Printer ne štampa' }));
    const onSaved = vi.fn();
    const onClose = vi.fn();
    render(<EditTicketDialog ticket={ticket()} onSaved={onSaved} onClose={onClose} />);

    const title = screen.getByLabelText('Title');
    await user.clear(title);
    await user.type(title, 'Printer ne štampa');
    await user.selectOptions(screen.getByLabelText('Priority'), 'High');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    await waitFor(() => expect(ticketsApi.update).toHaveBeenCalledTimes(1));
    expect(ticketsApi.update).toHaveBeenCalledWith('t1', {
      title: 'Printer ne štampa', description: '<p>Ne štampa</p>', priority: 'High', dueDateUtc: undefined, helpTopicId: undefined, categoryId: undefined,
    });
    expect(onSaved).toHaveBeenCalled();
    expect(onClose).toHaveBeenCalled();
  });

  it('asks for the title and the description, and says nothing to the server without them', async () => {
    const user = userEvent.setup();
    render(<EditTicketDialog ticket={ticket()} onSaved={() => {}} onClose={() => {}} />);

    await user.clear(screen.getByLabelText('Title'));
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('A title and a description are needed.')).toBeInTheDocument();
    expect(ticketsApi.update).not.toHaveBeenCalled();
  });

  it('has no priority or due date for a ticket that is not opened yet', () => {
    render(<EditTicketDialog ticket={ticket({ status: 'New', priority: null })} onSaved={() => {}} onClose={() => {}} />);

    expect(screen.getByLabelText('Title')).toBeInTheDocument();
    expect(screen.queryByLabelText('Priority')).not.toBeInTheDocument();
  });

  it('says what the server said when it refuses, and stays open', async () => {
    const user = userEvent.setup();
    vi.mocked(ticketsApi.update).mockRejectedValue({ response: { data: { message: 'Help topic not found.' } } });
    const onClose = vi.fn();
    render(<EditTicketDialog ticket={ticket()} onSaved={() => {}} onClose={onClose} />);

    await user.selectOptions(screen.getByLabelText('Help topic'), 'h2');
    await user.click(screen.getByRole('button', { name: 'Save' }));

    expect(await screen.findByText('Help topic not found.')).toBeInTheDocument();
    expect(onClose).not.toHaveBeenCalled();
  });
});

describe('the ticket page: correcting and deleting', () => {
  function renderPage() {
    return renderWithQuery(
      <MemoryRouter initialEntries={['/tickets/t1']}>
        <Routes>
          <Route path="/tickets/:id" element={<TicketDetailPage />} />
          <Route path="/tickets" element={<p>the list</p>} />
        </Routes>
      </MemoryRouter>
    );
  }

  beforeEach(() => vi.mocked(ticketsApi.getById).mockResolvedValue(ticket()));

  it('lets staff correct the ticket but only an administrator delete it', async () => {
    renderPage();
    expect(await screen.findByRole('button', { name: 'Edit ticket' })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Delete ticket' })).not.toBeInTheDocument();
  });

  it('offers neither to the client who wrote it', async () => {
    as('Client', 'c');
    renderPage();
    await screen.findByText(/Printer ne radi/);
    expect(screen.queryByRole('button', { name: 'Edit ticket' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Delete ticket' })).not.toBeInTheDocument();
  });

  it('asks first, then deletes the ticket for the administrator and goes back to the list', async () => {
    as('Admin', 'a1');
    vi.mocked(ticketsApi.remove).mockResolvedValue(undefined as never);
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole('button', { name: 'Delete ticket' }));
    expect(screen.getByText(/Ticket #100001 will be deleted for good/)).toBeInTheDocument();
    expect(ticketsApi.remove).not.toHaveBeenCalled();
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));

    await waitFor(() => expect(ticketsApi.remove).toHaveBeenCalledWith('t1'));
    expect(await screen.findByText('the list')).toBeInTheDocument();
  });

  it('says why the ticket was not deleted and stays on it', async () => {
    as('Admin', 'a1');
    vi.mocked(ticketsApi.remove).mockRejectedValue({ response: { data: { message: 'Nope.' } } });
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole('button', { name: 'Delete ticket' }));
    await user.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Delete' }));

    expect(await screen.findByText('Nope.')).toBeInTheDocument();
    expect(screen.queryByText('the list')).not.toBeInTheDocument();
  });
});

// ---------------------------------------------------------------- reopening

describe('reopening a closed ticket on the ticket page', () => {
  function renderPage() {
    return renderWithQuery(
      <MemoryRouter initialEntries={['/tickets/t1']}>
        <Routes>
          <Route path="/tickets/:id" element={<TicketDetailPage />} />
        </Routes>
      </MemoryRouter>
    );
  }
  const closed = (assignees: { userId: string; name: string }[]) => ticket({ status: 'Closed', resolutionSummary: 'Gotovo.', assignees });
  const reopenButton = () => screen.queryByRole('button', { name: 'Reopen ticket…' });

  it('is offered to an administrator for every ticket, even one nobody is on', async () => {
    as('Admin', 'a1');
    vi.mocked(ticketsApi.getById).mockResolvedValue(closed([]));
    renderPage();

    expect(await screen.findByRole('button', { name: 'Reopen ticket…' })).toBeInTheDocument();
  });

  it('is offered to an employee only for a ticket they are on, as the one it is assigned to or as help', async () => {
    as('Employee', 'u1');
    vi.mocked(ticketsApi.getById).mockResolvedValue(closed([{ userId: 'u9', name: 'Neko Drugi' }, { userId: 'u1', name: 'Ko Gleda' }]));
    renderPage();

    expect(await screen.findByRole('button', { name: 'Reopen ticket…' })).toBeInTheDocument();
  });

  it('is not offered to an employee for a ticket of a colleague, which they can still read', async () => {
    as('Employee', 'u1');
    vi.mocked(ticketsApi.getById).mockResolvedValue(closed([{ userId: 'u9', name: 'Neko Drugi' }]));
    renderPage();

    await screen.findByText('Gotovo.');
    expect(reopenButton()).not.toBeInTheDocument();
  });
});

// ---------------------------------------------------------------- closing needs time

describe('closing a ticket', () => {
  // The page stands the real form in for nothing above; here it is the subject.
  it('is not possible before some work time is on the ticket, and says so', async () => {
    const { CloseTicketForm: Real } = await vi.importActual<typeof import('./CloseTicketForm')>('./CloseTicketForm');
    render(<Real ticket={ticket({ workSessions: [] })} onClosed={() => {}} />);

    expect(screen.getByText('Enter the work time above before closing the ticket.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close ticket' })).toBeDisabled();
  });

  it('is possible once there is some, even a session that is still running', async () => {
    const { CloseTicketForm: Real } = await vi.importActual<typeof import('./CloseTicketForm')>('./CloseTicketForm');
    const running = { id: 's1', userId: 'u1', userName: 'Amra', startedAtUtc: new Date().toISOString(), endedAtUtc: null } as TicketWorkSessionDto;
    render(<Real ticket={ticket({ workSessions: [running] })} onClosed={() => {}} />);

    expect(screen.queryByText('Enter the work time above before closing the ticket.')).not.toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Close ticket' })).toBeEnabled();
  });
});

// ---------------------------------------------------------------- everybody on the ticket logs their own time

describe('the work time of a ticket with several people on it', () => {
  const amra = { userId: 'u1', name: 'Amra Agent' };
  const bego = { userId: 'u2', name: 'Bego Begić' };
  const sessionOf = (id: string, userId: string, userName: string): TicketWorkSessionDto => ({
    id, userId, userName, startedAtUtc: new Date(2026, 9, 12, 9, 0).toISOString(), endedAtUtc: new Date(2026, 9, 12, 10, 0).toISOString(),
  });

  async function renderEditor(extra: Partial<TicketDetailDto>) {
    const { WorkTimeEditor: Real } = await vi.importActual<typeof import('./WorkTimeEditor')>('./WorkTimeEditor');
    function Harness() {
      const [current, setCurrent] = useState(ticket({ assignedToUserId: 'u1', assignedToName: 'Amra Agent', assignees: [amra, bego], ...extra }));
      return <Real ticket={current} onChanged={setCurrent} />;
    }
    render(<Harness />);
  }

  it('lets a helper log their own time, in their own name', async () => {
    as('Employee', 'u2');
    vi.mocked(ticketsApi.addWorkSession).mockResolvedValue(ticket());
    const user = userEvent.setup();
    await renderEditor({});

    expect(screen.getByText('Log work by Bego Begić')).toBeInTheDocument();
    await user.type(screen.getByLabelText('Started date'), '12.10.2026');
    await user.type(screen.getByLabelText('Started time'), '0900');
    await user.type(screen.getByLabelText('Ended date'), '12.10.2026');
    await user.type(screen.getByLabelText('Ended time'), '1000');
    await user.click(screen.getByRole('button', { name: 'Add session' }));

    await waitFor(() => expect(ticketsApi.addWorkSession).toHaveBeenCalledTimes(1));
    expect(vi.mocked(ticketsApi.addWorkSession).mock.calls[0][3]).toBeUndefined(); // the server takes the sender's own time when nobody is named
  });

  it('gives somebody who is not on the ticket no form, and says why', async () => {
    as('Employee', 'u9');
    await renderEditor({});

    expect(screen.queryByRole('button', { name: 'Add session' })).not.toBeInTheDocument();
    expect(screen.getByText('Only the people who are on the ticket log work time on it.')).toBeInTheDocument();
  });

  it('shows the buttons of a session only to the person whose time it is', async () => {
    as('Employee', 'u2');
    await renderEditor({ workSessions: [sessionOf('s1', 'u1', 'Amra Agent'), sessionOf('s2', 'u2', 'Bego Begić')] });

    const rows = screen.getAllByRole('listitem');
    expect(within(rows[0]).queryByRole('button')).not.toBeInTheDocument(); // Amra's time: not Bego's to change
    expect(within(rows[1]).getAllByRole('button').length).toBeGreaterThan(0);
  });

  it('gives an administrator every session, and the choice of whose time to enter, which is sent with it', async () => {
    as('Admin', 'a1');
    vi.mocked(ticketsApi.addWorkSession).mockResolvedValue(ticket());
    const user = userEvent.setup();
    await renderEditor({ workSessions: [sessionOf('s1', 'u1', 'Amra Agent'), sessionOf('s2', 'u2', 'Bego Begić')] });

    const rows = screen.getAllByRole('listitem');
    expect(within(rows[0]).getAllByRole('button').length).toBeGreaterThan(0);
    expect(within(rows[1]).getAllByRole('button').length).toBeGreaterThan(0);
    expect(screen.getByText('Log work by Amra Agent')).toBeInTheDocument(); // the one it is assigned to, when the administrator is not on it
    await user.selectOptions(screen.getByRole('combobox', { name: 'Time of' }), 'u2');
    expect(screen.getByText('Log work by Bego Begić')).toBeInTheDocument();

    await user.type(screen.getByLabelText('Started date'), '12.10.2026');
    await user.type(screen.getByLabelText('Started time'), '1100');
    await user.type(screen.getByLabelText('Ended date'), '12.10.2026');
    await user.type(screen.getByLabelText('Ended time'), '1200');
    await user.click(screen.getByRole('button', { name: 'Add session' }));

    await waitFor(() => expect(ticketsApi.addWorkSession).toHaveBeenCalledTimes(1));
    expect(vi.mocked(ticketsApi.addWorkSession).mock.calls[0][3]).toBe('u2');
  });
});
