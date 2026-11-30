import { describe, expect, it } from 'vitest';
import { foldText, matchesWords } from './foldText';

describe('foldText', () => {
  it('ignores case and the marks on Bosnian letters', () => {
    expect(foldText('Šabanović ĐURĐEVIĆ Čačak')).toBe('sabanovic durdevic cacak');
  });
});

describe('matchesWords', () => {
  it('finds a firm by a part of its name, written with or without the marks', () => {
    expect(matchesWords('Žitoprerada Šamac d.o.o.', 'zito')).toBe(true);
    expect(matchesWords('Žitoprerada Šamac d.o.o.', 'SAMAC')).toBe(true);
  });
  it('needs every word, in any order', () => {
    expect(matchesWords('Žitoprerada Šamac d.o.o.', 'samac zito')).toBe(true);
    expect(matchesWords('Žitoprerada Šamac d.o.o.', 'samac mlin')).toBe(false);
  });
  it('matches everything when nothing is typed', () => {
    expect(matchesWords('Acme', '   ')).toBe(true);
  });
});
