import { useState } from 'react';
import { DateInput } from './DateInput';
import { TimeInput } from '../pages/tickets/workTime/TimeInput';
import { parseTime } from '../pages/tickets/workTime/workTimeModel';

/** A date and a time as one value, "yyyy-MM-ddTHH:mm" (the form of the browser's own field), or "" while either is missing or is not one. */
function compose(date: string, time: string): string {
  const understood = parseTime(time);
  return date && understood ? `${date}T${understood}` : '';
}

function split(value: string) {
  const [date = '', time = ''] = value.split('T');
  return { date, time: time.slice(0, 5) };
}

/** A moment written as a date (day, month, year) and a 24-hour time, the same on every computer. See DateInput and TimeInput. */
export function DateTimeInput({ value, onChange, label, timeLabel }: { value: string; onChange: (value: string) => void; label: string; timeLabel: string }) {
  const [parts, setParts] = useState(() => ({ ...split(value), seen: value }));
  // The value changed by itself (a form that was filled in, or emptied): the two fields follow it. When it is what they just made, they stay as typed.
  if (parts.seen !== value) setParts(compose(parts.date, parts.time) === value ? { ...parts, seen: value } : { ...split(value), seen: value });

  function update(date: string, time: string) {
    const composed = compose(date, time);
    setParts({ date, time, seen: composed });
    onChange(composed);
  }

  return (
    <span className="inline-flex items-center gap-1.5">
      <DateInput label={label} value={parts.date} onChange={(d) => update(d, parts.time)} />
      <TimeInput label={timeLabel} value={parts.time} onChange={(tm) => update(parts.date, tm)} />
    </span>
  );
}
