import { describe, expect, it } from 'vitest';
import { formatDateText, formatMonthText, parseDateText, parseMonthText } from './dateText';

describe('parseDateText', () => {
  it('reads day, month and year, however they are separated', () => {
    expect(parseDateText('27.11.2026')).toBe('2026-11-27');
    expect(parseDateText('27/11/2026')).toBe('2026-11-27');
    expect(parseDateText('27-11-2026')).toBe('2026-11-27');
    expect(parseDateText('7.1.2026')).toBe('2026-01-07');
    expect(parseDateText('27.11.2026.')).toBe('2026-11-27');
    expect(parseDateText('  27.11.2026 ')).toBe('2026-11-27');
  });

  it('reads the eight digits alone', () => {
    expect(parseDateText('27112026')).toBe('2026-11-27');
  });

  it('reads the day first, never the month: 03.04.2026 is the third of April', () => {
    expect(parseDateText('03.04.2026')).toBe('2026-04-03');
  });

  it('says nothing for an empty field and null for what is not a date', () => {
    expect(parseDateText('')).toBe('');
    expect(parseDateText('   ')).toBe('');
    expect(parseDateText('27.11')).toBeNull();
    expect(parseDateText('27.11.26')).toBeNull();
    expect(parseDateText('abc')).toBeNull();
    expect(parseDateText('2026-11-27')).toBeNull();
  });

  it('refuses a day that does not exist, and accepts the 29th of February only in a leap year', () => {
    expect(parseDateText('31.11.2026')).toBeNull();
    expect(parseDateText('00.01.2026')).toBeNull();
    expect(parseDateText('01.13.2026')).toBeNull();
    expect(parseDateText('29.02.2026')).toBeNull();
    expect(parseDateText('29.02.2028')).toBe('2028-02-29');
  });
});

describe('formatDateText', () => {
  it('writes day, month, year, and nothing for nothing', () => {
    expect(formatDateText('2026-11-27')).toBe('27.11.2026');
    expect(formatDateText('2026-11-27T10:30')).toBe('27.11.2026');
    expect(formatDateText('')).toBe('');
  });

  it('is what parseDateText reads back', () => {
    expect(parseDateText(formatDateText('2026-01-05'))).toBe('2026-01-05');
  });
});

describe('months', () => {
  it('are read and written month first, then the year', () => {
    expect(parseMonthText('11.2026')).toBe('2026-11');
    expect(parseMonthText('1/2026')).toBe('2026-01');
    expect(parseMonthText('112026')).toBe('2026-11');
    expect(parseMonthText('')).toBe('');
    expect(parseMonthText('13.2026')).toBeNull();
    expect(parseMonthText('11.26')).toBeNull();
    expect(formatMonthText('2026-11')).toBe('11.2026');
    expect(formatMonthText('')).toBe('');
  });
});
