// What the script of the film page decides while the page stays open: one "next" ticket for the page, and the time to
// it in words. The rest of the page (filters, order, cinemas) is drawn on the server and tested in
// tests/CinePosto.Web.Tests/Film.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadLanguage } from '../js/i18n.js';
import { pageStates, durationText, trailerSrc, isInView, reminderSummary } from '../js/film.js';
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

test('the page moves to an opened trailer only when a part of it is out of view', () => {
  assert.equal(isInView({ top: 200, bottom: 560 }, 77, 730), true);
  assert.equal(isInView({ top: 77, bottom: 730 }, 77, 730), true);
  assert.equal(isInView({ top: 640, bottom: 900 }, 69, 700), false); // below the window, as on a phone
  assert.equal(isInView({ top: 40, bottom: 400 }, 69, 700), false); // under the header
  assert.equal(isInView({ top: 80, bottom: 500 }, 69, 390), false); // higher than the window
});

test('the trailer plays in the privacy-enhanced player, and only a YouTube video id gets there', () => {
  assert.equal(trailerSrc('dQw4w9WgXcQ'), 'https://www.youtube-nocookie.com/embed/dQw4w9WgXcQ?autoplay=1&rel=0&playsinline=1');
  for (const key of ['', 'short', 'dQw4w9WgXcQ1', 'dQw4w9WgX/Q', 'dQw4w9WgXc"', null, undefined, 12345678901]) {
    assert.equal(trailerSrc(key), null);
  }
});

test('the summary of the reminder says the showing and the alarm chosen, as the server does', async () => {
  await loadLanguage('it', loader);
  assert.equal(
    reminderSummary('Dune, UCI Cinemas Perugia, mercoledì 16 dicembre, dalle 20:30 alle 23:01', 'un giorno prima'),
    'Dune, UCI Cinemas Perugia, mercoledì 16 dicembre, dalle 20:30 alle 23:01. Avviso un giorno prima.');
});
