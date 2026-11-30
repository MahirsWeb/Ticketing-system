import '@testing-library/jest-dom/vitest';
import { afterEach, beforeEach } from 'vitest';
import { cleanup } from '@testing-library/react';

// The application starts in Bosnian when nobody has chosen a language. The tests were written with English texts, so each starts with English chosen,
// the way a person who switched the language would; a test that is about the default (translations.test.tsx) empties the storage itself.
beforeEach(() => {
  localStorage.setItem('tst-language', 'en');
});

// Every test starts from an empty page and an empty browser storage.
afterEach(() => {
  cleanup();
  localStorage.clear();
  sessionStorage.clear();
});
