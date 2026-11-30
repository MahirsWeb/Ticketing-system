/**
 * The text as it is compared when somebody searches: without upper case and without the marks on č, ć, š, ž and the like, and with đ as d,
 * so that "sabanovic" finds "Šabanović". Bosnian is written both ways in practice, and a search should not depend on which.
 */
export function foldText(text: string): string {
  return text
    .normalize('NFD')
    .replace(/[̀-ͯ]/g, '')
    .replace(/[đĐ]/g, 'd')
    .toLowerCase();
}

/** Whether every word that was typed is somewhere in the text (in any order); nothing typed matches everything. */
export function matchesWords(text: string, typed: string): boolean {
  const words = foldText(typed).split(/\s+/).filter(Boolean);
  if (words.length === 0) return true;
  const haystack = foldText(text);
  return words.every((w) => haystack.includes(w));
}
