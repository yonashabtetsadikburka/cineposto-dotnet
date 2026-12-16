// What the script of the film page decides while the page stays open: one "next" ticket for the page, and the time to
// it in words. The rest of the page (filters, order, cinemas) is drawn on the server and tested in
// tests/CinePosto.Web.Tests/Film.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadLanguage } from '../js/i18n.js';
import { pageStates, durationText } from '../js/film.js';
import { minutesOf } from '../js/home.js';

const loader = async (language) => JSON.parse(readFileSync(new URL(`../i18n/${language}.json`, import.meta.url), 'utf8'));

const TODAY = '2026-11-28';
const NOW = { date: TODAY, minutes: minutesOf('14:37') };

test('the earliest time still to come of the whole page is the only next one', () => {
  // Two cards: 17:30 in the first, 16:00 in the second.
  assert.deepEqual(pageStates(['10:30', '17:30', '14:10', '16:00'], TODAY, NOW), ['past', 'later', 'past', 'next']);
  assert.deepEqual(pageStates(['16:00', '16:00'], TODAY, NOW), ['next', 'later']);
  assert.deepEqual(pageStates(['10:30'], TODAY, NOW), ['past']);
  assert.deepEqual(pageStates(['10:30', '16:00'], '2026-11-29', NOW), ['later', 'later']);
});

test('on a tie the next time is the one of the nearest cinema, as the server chooses', () => {
  assert.deepEqual(pageStates(['16:00', '16:00'], TODAY, NOW, [7.4, 2.1]), ['later', 'next']);
  assert.deepEqual(pageStates(['16:00', '15:00'], TODAY, NOW, [1, 30]), ['later', 'next']);
  assert.deepEqual(pageStates(['16:00', '16:00'], TODAY, NOW, [3, 3]), ['next', 'later']);
});

test('the time to the next showing is written in hours and minutes', async () => {
  await loadLanguage('it', loader);
  assert.equal(durationText(83), '1 ora e 23 minuti');
  assert.equal(durationText(45), '45 minuti');
  assert.equal(durationText(1), '1 minuto');
  assert.equal(durationText(120), '2 ore');
  await loadLanguage('en', loader);
  assert.equal(durationText(61), '1 hour and 1 minute');
  await loadLanguage('it', loader);
});
