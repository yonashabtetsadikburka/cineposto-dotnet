// The poster of a film stays in view (position: sticky) only from a width where the page of the film has two columns:
// in one column it would cover the showtimes that scroll under it.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';

const css = (file) => readFileSync(new URL(`../css/${file}`, import.meta.url), 'utf8');
const px = (text, pattern) => Number(text.match(pattern)?.[1]);

// The widest scrollbar of a desktop browser.
const SCROLLBAR = 17;

test('the poster of a film is sticky only where the two columns fit side by side', () => {
  const pages = css('pages.css');
  const responsive = css('responsive.css');

  const side = px(pages, /\.film-side\s*\{[^}]*flex:\s*0 1 (\d+)px/);
  const main = px(pages, /\.film-main\s*\{[^}]*flex:\s*\d+ 1 (\d+)px/);
  const gap = px(pages, /\.film-layout\s*\{[^}]*gap:\s*\d+px (\d+)px/);
  const gutter = px(responsive, /--gutter:\s*(\d+)px/);
  assert.ok(side > 0 && main > 0 && gap > 0 && gutter > 0, 'the sizes of the page of a film are found');

  // Each @media with its rules, and the smallest width of those that make the poster sticky.
  const sticky = [...responsive.matchAll(/@media \(min-width: (\d+)px\) \{([\s\S]*?)\n\}/g)]
    .filter(([, , body]) => /\.film-side\s*\{[^}]*position:\s*sticky/.test(body))
    .map(([, width]) => Number(width));
  assert.equal(sticky.length, 1, 'one place makes the poster sticky');
  assert.doesNotMatch(pages, /\.film-side\s*\{[^}]*position:\s*sticky/, 'never outside a @media');

  const twoColumns = side + gap + main + 2 * gutter + SCROLLBAR;
  assert.ok(sticky[0] >= twoColumns, `sticky from ${sticky[0]}px, two columns from ${twoColumns}px`);
});
