// Some sources send titles in capital letters. Those are shown in sentence case, as Italian titles are
// written. A title with at least one small letter is left as the source has it.

// Roman numerals from II to XX. A single I, V or X is left out: it is too often a word or an initial.
const ROMAN = /^(?:II|III|IV|VI|VII|VIII|IX|XI|XII|XIII|XIV|XV|XVI|XVII|XVIII|XIX|XX)$/;
const EDGES = /^[^\p{L}\p{N}]+|[^\p{L}\p{N}]+$/gu;

// Words that keep their capitals: with digits (3D, 4K, F1), dotted initials (M.A.S.H.) and a roman numeral
// that ends the title or a part of it ("ROCKY IV", "PARTE II: ...").
function keepsCapitals(word, closesPart) {
  const bare = word.replace(EDGES, '');
  if (/\p{N}/u.test(bare) && /\p{L}/u.test(bare)) return true;
  if (/^(?:\p{L}\.){2,}$/u.test(word)) return true;
  return closesPart && ROMAN.test(bare);
}

export function displayTitle(title, locale = 'it-IT') {
  const text = String(title ?? '');
  if (/\p{Ll}/u.test(text) || (text.match(/\p{Lu}/gu)?.length ?? 0) < 2) return text;

  // Capital letter at the start and after the end of a sentence, a colon or a spaced dash.
  const cased = text.toLocaleLowerCase(locale).replace(
    /(^[^\p{L}\p{N}]*|[.!?:]\s+|\s[-–—]\s+)(\p{L})/gu,
    (match, before, letter) => before + letter.toLocaleUpperCase(locale),
  );

  const originals = text.split(/(\s+)/);
  return cased
    .split(/(\s+)/)
    .map((word, i) => {
      const original = originals[i];
      const next = originals[i + 2];
      const closesPart = next === undefined || /[:.!?]$/.test(original) || /^[-–—:]/.test(next);
      return keepsCapitals(original, closesPart) ? original : word;
    })
    .join('');
}
