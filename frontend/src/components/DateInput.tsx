import { useRef, useState } from 'react';
import clsx from 'clsx';
import { formatDateText, formatMonthText, parseDateText, parseMonthText } from '../lib/dateText';
import { useLanguage } from '../i18n/LanguageContext';

/**
 * A date written day, month, year ("27.11.2026"), the same on every computer. The browser's own date field follows the setting of the computer
 * (month first on an English one), so this is a text field that reads and writes the form used here, with the browser's calendar one click away.
 * `value` is "yyyy-MM-dd" or "" (the form the server and the rest of the application use); `onChange` gives the same, and "" while what is typed
 * is not a date, so a half-written date is never taken for another one. When the field is left, a date that was understood is written in full
 * ("7.1.2026" as "07.01.2026"), and one that was not is left as it was typed and marked.
 */
export function DateInput(props: FieldProps) {
  return <TypedField {...props} kind="date" />;
}

/** The same for a month: "11.2026", with "yyyy-MM" as the value. */
export function MonthInput(props: FieldProps) {
  return <TypedField {...props} kind="month" />;
}

interface FieldProps {
  value: string;
  onChange: (value: string) => void;
  /** What a screen reader says for the field. */
  label: string;
  className?: string;
  disabled?: boolean;
  required?: boolean;
}

const KINDS = {
  date: { parse: parseDateText, format: formatDateText, native: 'date', width: 'w-28' },
  month: { parse: parseMonthText, format: formatMonthText, native: 'month', width: 'w-24' },
} as const;

function TypedField({ value, onChange, label, className, disabled, required, kind }: FieldProps & { kind: keyof typeof KINDS }) {
  const { t } = useLanguage();
  const k = KINDS[kind];
  const nativeRef = useRef<HTMLInputElement>(null);
  // What is shown, and the value it stood for the last time it was looked at. When the screen changes the value by itself (a form that is emptied,
  // a button that says "today") the text follows it; when the value is what was just typed, the text is left exactly as it was typed.
  const [shown, setShown] = useState({ text: k.format(value), seen: value });
  if (shown.seen !== value) setShown({ text: (k.parse(shown.text) ?? '') === value ? shown.text : k.format(value), seen: value });

  const understood = k.parse(shown.text);

  function typed(text: string) {
    const parsed = k.parse(text) ?? '';
    setShown({ text, seen: parsed });
    onChange(parsed);
  }

  return (
    <span className="relative inline-flex items-center gap-1">
      <input
        type="text"
        aria-label={label}
        aria-invalid={understood === null}
        inputMode="numeric"
        autoComplete="off"
        placeholder={t(kind === 'date' ? 'common_datePlaceholder' : 'common_monthPlaceholder')}
        value={shown.text}
        disabled={disabled}
        required={required}
        onChange={(e) => typed(e.target.value)}
        onBlur={() => {
          if (understood && k.format(understood) !== shown.text) setShown({ text: k.format(understood), seen: understood });
        }}
        className={clsx(
          k.width,
          'rounded-md border border-slate-300 px-2 py-1.5 text-center text-sm tabular-nums focus:border-blue-600 focus:outline-none focus:ring-1 focus:ring-blue-600 disabled:opacity-60 aria-[invalid=true]:border-red-500 aria-[invalid=true]:ring-1 aria-[invalid=true]:ring-red-500',
          className
        )}
      />
      <button
        type="button"
        disabled={disabled}
        aria-label={`${label}: ${t(kind === 'date' ? 'common_pickDate' : 'common_pickMonth')}`}
        onClick={() => {
          // Not every browser can open its calendar from a script; where it cannot, the date is typed.
          try {
            nativeRef.current?.showPicker?.();
          } catch {
            /* the calendar could not be opened */
          }
        }}
        className="rounded-md border border-transparent px-1 text-sm text-slate-600 hover:bg-slate-100 focus-visible:border-blue-600 disabled:opacity-60"
      >
        <svg aria-hidden viewBox="0 0 20 20" className="h-4 w-4" fill="none" stroke="currentColor" strokeWidth="1.6">
          <rect x="3" y="4.5" width="14" height="12" rx="2" />
          <path d="M3 8.5h14M7 3v3M13 3v3" strokeLinecap="round" />
        </svg>
      </button>
      {/* The browser's calendar, kept out of sight: it only gives its choice back, which is written the way it is written here. */}
      <input
        ref={nativeRef}
        type={k.native}
        tabIndex={-1}
        aria-hidden
        aria-label={`${label}: ${t(kind === 'date' ? 'common_pickDate' : 'common_pickMonth')}`}
        value={value}
        onChange={(e) => typed(k.format(e.target.value))}
        className="pointer-events-none absolute bottom-0 left-0 h-0 w-0 opacity-0"
      />
    </span>
  );
}
