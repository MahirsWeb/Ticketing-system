import { describe, expect, it, vi } from 'vitest';
import { useState } from 'react';
import { render, screen } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { DateInput, MonthInput } from './DateInput';
import { DateTimeInput } from './DateTimeInput';

function Day({ start = '', spy }: { start?: string; spy?: (v: string) => void }) {
  const [value, setValue] = useState(start);
  return (
    <>
      <DateInput
        label="Day"
        value={value}
        onChange={(v) => {
          spy?.(v);
          setValue(v);
        }}
      />
      <button onClick={() => setValue('2026-02-03')}>set from outside</button>
      <button onClick={() => setValue('')}>empty from outside</button>
      <output aria-label="kept">{value}</output>
    </>
  );
}

describe('a date field', () => {
  it('shows a date day, month, year, whatever way the computer is set', () => {
    render(<Day start="2026-11-27" />);

    expect(screen.getByLabelText('Day')).toHaveValue('27.11.2026');
  });

  it('gives the date back as yyyy-MM-dd as soon as what is typed is a date', async () => {
    const user = userEvent.setup();
    const spy = vi.fn();
    render(<Day spy={spy} />);

    await user.type(screen.getByLabelText('Day'), '7.1.2026');

    expect(spy).toHaveBeenLastCalledWith('2026-01-07');
    expect(screen.getByLabelText('kept')).toHaveTextContent('2026-01-07');
  });

  it('gives back nothing, not the last date, while what is typed is not a date, and marks it', async () => {
    const user = userEvent.setup();
    const spy = vi.fn();
    render(<Day start="2026-11-27" spy={spy} />);
    const field = screen.getByLabelText('Day');

    await user.clear(field);
    await user.type(field, '31.11.20');

    expect(spy).toHaveBeenLastCalledWith('');
    expect(field).toHaveAttribute('aria-invalid', 'true');
    expect(field).toHaveValue('31.11.20'); // what was typed stays, it is not turned into something else
  });

  it('writes a date that was understood in full when the field is left, and leaves one that was not as it was typed', async () => {
    const user = userEvent.setup();
    render(<Day />);
    const field = screen.getByLabelText('Day');

    await user.type(field, '7/1/2026');
    await user.tab();
    expect(field).toHaveValue('07.01.2026');

    await user.clear(field);
    await user.type(field, '99.99.2026');
    await user.tab();
    expect(field).toHaveValue('99.99.2026');
  });

  it('follows the screen when the screen changes the date by itself, and can be emptied by it', async () => {
    const user = userEvent.setup();
    render(<Day start="2026-11-27" />);

    await user.click(screen.getByRole('button', { name: 'set from outside' }));
    expect(screen.getByLabelText('Day')).toHaveValue('03.02.2026');

    await user.click(screen.getByRole('button', { name: 'empty from outside' }));
    expect(screen.getByLabelText('Day')).toHaveValue('');
  });

  it('has a button for the calendar of the browser, named for what it picks', () => {
    render(<Day />);

    expect(screen.getByRole('button', { name: 'Day: choose from the calendar' })).toBeInTheDocument();
  });
});

describe('a month field', () => {
  it('is written month first and gives the month back as yyyy-MM', async () => {
    const user = userEvent.setup();
    const spy = vi.fn();
    function Month() {
      const [value, setValue] = useState('2026-03');
      return (
        <MonthInput
          label="Month"
          value={value}
          onChange={(v) => {
            spy(v);
            setValue(v);
          }}
        />
      );
    }
    render(<Month />);
    const field = screen.getByLabelText('Month');
    expect(field).toHaveValue('03.2026');

    await user.clear(field);
    await user.type(field, '11.2026');

    expect(spy).toHaveBeenLastCalledWith('2026-11');
  });
});

describe('a date and time field', () => {
  function Moment({ start = '', spy }: { start?: string; spy?: (v: string) => void }) {
    const [value, setValue] = useState(start);
    return (
      <>
        <DateTimeInput
          label="Date"
          timeLabel="Time"
          value={value}
          onChange={(v) => {
            spy?.(v);
            setValue(v);
          }}
        />
        <output aria-label="kept">{value}</output>
      </>
    );
  }

  it('shows the date day first and the time in 24 hours', () => {
    render(<Moment start="2026-06-10T13:05" />);

    expect(screen.getByLabelText('Date')).toHaveValue('10.06.2026');
    expect(screen.getByLabelText('Time')).toHaveValue('13:05');
  });

  it('is one moment, yyyy-MM-ddTHH:mm, only when both the date and the time are there', async () => {
    const user = userEvent.setup();
    const spy = vi.fn();
    render(<Moment spy={spy} />);

    await user.type(screen.getByLabelText('Date'), '10.06.2026');
    expect(spy).toHaveBeenLastCalledWith(''); // no time yet: not a moment
    await user.type(screen.getByLabelText('Time'), '0915');

    expect(spy).toHaveBeenLastCalledWith('2026-06-10T09:15');
  });

  it('becomes nothing again when one of its parts is taken away', async () => {
    const user = userEvent.setup();
    render(<Moment start="2026-06-10T13:05" />);

    await user.clear(screen.getByLabelText('Date'));

    expect(screen.getByLabelText('kept')).toHaveTextContent('');
    expect(screen.getByLabelText('Time')).toHaveValue('13:05'); // the time is not lost with it
  });
});
