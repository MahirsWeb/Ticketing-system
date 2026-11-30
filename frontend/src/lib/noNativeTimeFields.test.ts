import { describe, expect, it } from 'vitest';
import { readFileSync, readdirSync, statSync } from 'node:fs';
import { join, relative, resolve } from 'node:path';

// A browser's own time field shows AM and PM (and its date field shows the month first) when the computer is set to English, whatever the language of the
// application. The screens write time in 24 hours and dates day first, with the fields of their own (DateInput, MonthInput, DateTimeInput, TimeInput),
// and this keeps a native field from coming back, or a time written with AM and PM.

const SRC = resolve(__dirname, '..');
/** The one place that has a native date field on purpose: the calendar of the browser, kept out of sight behind the field that is written day first. */
const ALLOWED = new Set(['components/DateInput.tsx']);

function files(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return name === 'build' ? [] : files(path);
    return /\.tsx?$/.test(name) && !/\.test\.tsx?$/.test(name) && !/generated/.test(name) ? [path] : [];
  });
}

describe('the fields for a date and a time', () => {
  // What is read is the code, not the comments that talk about the native fields.
  const withoutComments = (text: string) => text.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:])\/\/.*$/gm, '$1');
  const sources = files(SRC).map((path) => ({ file: relative(SRC, path).replace(/\\/g, '/'), text: withoutComments(readFileSync(path, 'utf8')) }));

  it('are never the browser\'s own (type="date", "time", "datetime-local", "month")', () => {
    const found = sources.filter((s) => !ALLOWED.has(s.file) && /type=\{?["'](date|time|datetime-local|month)["']\}?/.test(s.text)).map((s) => s.file);
    expect(found).toEqual([]);
  });

  it('are never written with AM and PM (hour12, the "a" and "p" patterns of a format, toLocaleTimeString)', () => {
    const found = sources
      .filter((s) => /hour12|toLocaleTimeString|format\([^)]*,\s*['"][^'"]*(\ba\b|\bp\b|hh:mm|h:mm)[^'"]*['"]/.test(s.text))
      .map((s) => s.file);
    expect(found).toEqual([]);
  });

  it('really read the screens (the checks above are not passing because they found nothing)', () => {
    expect(sources.length).toBeGreaterThan(150);
    expect(sources.some((s) => s.file === 'components/DateInput.tsx')).toBe(true);
  });
});
