/**
 * Dates as people write them here: day, month, year ("27.11.2026"). The browser's own date field shows them the way the computer is set
 * (month first on an English one), so the screens that ask for a date use their own field, and these are what it reads and writes.
 * Inside the application a date is always "yyyy-MM-dd" (a month "yyyy-MM"), the form the server and the date fields of a form already use.
 */

const pad = (n: number) => String(n).padStart(2, '0');

function exists(year: number, month: number, day: number): boolean {
  if (year < 1000 || year > 9999 || month < 1 || month > 12 || day < 1) return false;
  return day <= new Date(year, month, 0).getDate();
}

/**
 * What a person typed as a date, as "yyyy-MM-dd". Day, month and a four-digit year, told apart by a dot, a slash or a dash ("27.11.2026",
 * "7/1/2026", "27-11-2026"), with or without a dot at the end, or the eight digits alone ("27112026"). An empty field is "" (nothing); anything
 * else, and a day that does not exist ("31.11.2026"), is null. Never a different date from the one typed.
 */
export function parseDateText(raw: string): string | null {
  const text = raw.trim();
  if (text === '') return '';
  const match = text.match(/^(\d{1,2})[./-](\d{1,2})[./-](\d{4})\.?$/) ?? text.match(/^(\d{2})(\d{2})(\d{4})$/);
  if (!match) return null;
  const [day, month, year] = [Number(match[1]), Number(match[2]), Number(match[3])];
  return exists(year, month, day) ? `${year}-${pad(month)}-${pad(day)}` : null;
}

/** "yyyy-MM-dd" as "dd.MM.yyyy"; whatever is not such a date (an empty field) is "". */
export function formatDateText(iso: string): string {
  const match = iso.match(/^(\d{4})-(\d{2})-(\d{2})/);
  return match ? `${match[3]}.${match[2]}.${match[1]}` : '';
}

/** What a person typed as a month ("11.2026", "11/2026", "112026"), as "yyyy-MM"; "" for nothing, null for what is not a month. */
export function parseMonthText(raw: string): string | null {
  const text = raw.trim();
  if (text === '') return '';
  const match = text.match(/^(\d{1,2})[./-](\d{4})\.?$/) ?? text.match(/^(\d{2})(\d{4})$/);
  if (!match) return null;
  const [month, year] = [Number(match[1]), Number(match[2])];
  return exists(year, month, 1) ? `${year}-${pad(month)}` : null;
}

/** "yyyy-MM" as "MM.yyyy"; whatever is not such a month is "". */
export function formatMonthText(iso: string): string {
  const match = iso.match(/^(\d{4})-(\d{2})/);
  return match ? `${match[2]}.${match[1]}` : '';
}
