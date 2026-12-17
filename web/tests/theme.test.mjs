// The color tokens: text keeps a contrast of 4.5:1 in both themes, and no other file writes a color.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync, readdirSync } from 'node:fs';

const cssDir = new URL('../css/', import.meta.url);
const read = (file) => readFileSync(new URL(file, cssDir), 'utf8').replace(/\/\*[\s\S]*?\*\//g, '');

function tokens(css, selector) {
  const start = css.indexOf(`${selector} {`);
  assert.ok(start >= 0, `missing block ${selector}`);
  const block = css.slice(start, css.indexOf('}', start));
  return Object.fromEntries([...block.matchAll(/--([\w-]+):\s*(#[0-9A-Fa-f]{6})\b/g)].map((m) => [m[1], m[2]]));
}

const variables = read('variables.css');
const dark = tokens(variables, ':root');
const light = { ...dark, ...tokens(variables, ':root[data-theme="light"]') };

function luminance(hex) {
  const [r, g, b] = [1, 3, 5]
    .map((i) => parseInt(hex.slice(i, i + 2), 16) / 255)
    .map((v) => (v <= 0.04045 ? v / 12.92 : ((v + 0.055) / 1.055) ** 2.4));
  return 0.2126 * r + 0.7152 * g + 0.0722 * b;
}

function contrast(a, b) {
  const [high, low] = [luminance(a), luminance(b)].sort((x, y) => y - x);
  return (high + 0.05) / (low + 0.05);
}

function assertReadable(theme, name, text, surface, minimum = 4.5) {
  const ratio = contrast(theme[text], theme[surface]);
  assert.ok(ratio >= minimum, `${name}: --${text} on --${surface} is ${ratio.toFixed(2)}, below ${minimum}`);
}

test('ink and muted text are readable on every surface, in both themes', () => {
  for (const [name, theme] of Object.entries({ dark, light })) {
    for (const surface of ['bg', 'surf', 'surf2']) {
      assertReadable(theme, name, 'ink', surface);
      assertReadable(theme, name, 'muted', surface);
    }
  }
});

test('the theme of the device has every value of the light theme', () => {
  const block = (selector) => {
    const start = variables.indexOf(`${selector} {`);
    assert.ok(start >= 0, `missing block ${selector}`);
    return variables.slice(variables.indexOf('{', start) + 1, variables.indexOf('}', start)).split(';').map((line) => line.trim()).filter(Boolean);
  };
  assert.match(variables, /@media \(prefers-color-scheme: light\) \{\s*:root\[data-theme="auto"\]/);
  assert.deepEqual(block(':root[data-theme="auto"]'), block(':root[data-theme="light"]'));
});

test('the text of a started ticket is readable where it is used', () => {
  // Tickets sit on the page and on the cinema blocks, never on --surf2.
  for (const surface of ['bg', 'surf']) assertReadable(dark, 'dark', 'past', surface);
  for (const surface of ['bg', 'surf', 'surf2']) assertReadable(light, 'light', 'past', surface);
  // The one pair below the limit: if it ever passes, the note in variables.css can go.
  assert.ok(contrast(dark.past, dark.surf2) < 4.5);
});

test('text on red is dark: white would not be readable', () => {
  assertReadable(dark, 'dark', 'onred', 'red');
  assertReadable(light, 'light', 'onred', 'red');
  assert.ok(contrast('#FFFFFF', dark.red) < 4.5);
});

test('the texts of the hero are readable on its dark background', () => {
  // The hero is dark in both themes, so it keeps the gold of the dark theme.
  for (const text of ['hero-ink', 'hero-meta', 'hero-text', 'hero-past', 'hero-gold']) {
    assertReadable(dark, 'hero', text, 'hero-bg');
    assertReadable(light, 'hero (light theme)', text, 'hero-bg');
  }
});

test('the initials on the color of a chain are readable', () => {
  for (const chain of ['chain-uci', 'chain-thespace']) assertReadable(dark, 'chain', 'onchain', chain);
});

test('the gold countdown is readable text in both themes', () => {
  for (const surface of ['bg', 'surf']) {
    assertReadable(dark, 'dark', 'gold', surface);
    assertReadable(light, 'light', 'gold', surface);
  }
});

test('the outline of a later ticket and the focus ring stand out (3:1)', () => {
  for (const surface of ['bg', 'surf']) {
    assertReadable(dark, 'dark', 'redline', surface, 3);
    assertReadable(light, 'light', 'redline', surface, 3);
  }
  for (const surface of ['bg', 'surf', 'surf2']) {
    assertReadable(dark, 'dark', 'focus', surface, 3);
    assertReadable(light, 'light', 'focus', surface, 3);
  }
  assertReadable(dark, 'hero', 'hero-ink', 'hero-bg', 3);
});

test('only variables.css writes color values', () => {
  for (const file of readdirSync(cssDir).filter((f) => f.endsWith('.css') && f !== 'variables.css')) {
    // An id selector such as #map does not match: after the hex digits the word has to end.
    const colors = read(file).match(/#[0-9A-Fa-f]{3,8}\b(?![\w-])|\b(?:rgba?|hsla?)\(/g) ?? [];
    assert.deepEqual(colors, [], `${file} writes colors: ${colors.join(', ')}`);
  }
});

test('the fonts are served by the app, never by a font service', () => {
  const html = readFileSync(new URL('../../src/CinePosto.Web/Pages/Shared/_Layout.cshtml', import.meta.url), 'utf8');
  const everything = [html, ...readdirSync(cssDir).map(read)].join('\n');
  assert.doesNotMatch(everything, /fonts\.googleapis\.com|fonts\.gstatic\.com/);
  for (const [, path] of read('fonts.css').matchAll(/url\('\.\.\/([^']+)'\)/g)) {
    assert.ok(readFileSync(new URL(`../${path}`, import.meta.url)).length > 1000, `missing font ${path}`);
  }
  for (const family of ['dela-gothic-one', 'bricolage-grotesque']) {
    assert.match(readFileSync(new URL(`../assets/fonts/OFL-${family}.txt`, import.meta.url), 'utf8'), /SIL Open Font License, Version 1\.1/);
  }
});
