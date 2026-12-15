// What the scripts still decide on the home: the states of the start times while the page stays open, and the helpers
// shared with the other pages (titles, posters, search, safe addresses). The rules of the home itself are drawn on the
// server and tested in tests/CinePosto.Web.Tests/Home.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { buildCatalog } from '../js/data.js';
import { ticketStates, heroLead, minutesOf, splitTimes, rotates, soonMinutes, ROTATION_MS } from '../js/home.js';
import { displayTitle } from '../js/titles.js';
import { fitsCover } from '../js/poster.js';
import { searchCinemas } from '../js/search.js';
import { webUrl } from '../js/util.js';

const TODAY = '2026-11-28';
const TOMORROW = '2026-11-29';
// 14:37 in Rome, as in the mockup.
const NOW = { date: TODAY, minutes: minutesOf('14:37') };

const cinema = (slug, name, city) => ({ slug, name, city, address: '', region: 'Umbria', latitude: 43, longitude: 12, website: null });
const film = (id, title) => ({ id, slug: `film-${id}`, title, originalTitle: null, poster: null, backdrop: null, description: null, director: null, durationMinutes: 100, genres: [] });
const showing = (filmId, cinemaSlug, date, times, extra = {}) => ({ filmId, cinemaSlug, date, times, screen: null, language: 'ITA', sourceUrl: null, sessionAttributes: [], ...extra });

test('a start time is past only today and only once it has gone by', () => {
  assert.deepEqual(ticketStates(['14:10', '14:37', '21:00'], TODAY, NOW), ['past', 'later', 'later']);
  assert.deepEqual(ticketStates(['00:10'], TOMORROW, NOW), ['later']);
  assert.deepEqual(ticketStates(['00:10'], '2026-09-22', NOW), ['later']);
});

test('a group that marks its next showing marks the first one that has not started, only today', () => {
  assert.deepEqual(ticketStates(['14:10', '15:20', '17:00'], TODAY, NOW, { markNext: true }), ['past', 'next', 'later']);
  assert.deepEqual(ticketStates(['14:10', '14:20'], TODAY, NOW, { markNext: true }), ['past', 'past']);
  assert.deepEqual(ticketStates(['15:20', '17:00'], TOMORROW, NOW, { markNext: true }), ['later', 'later']);
});

test('the hero counts down within two hours, names the time further away, and ends with the day', () => {
  assert.deepEqual(heroLead(['14:10', '15:20'], TODAY, NOW), { kind: 'countdown', minutes: 43, time: '15:20' });
  assert.deepEqual(heroLead(['14:37'], TODAY, NOW), { kind: 'countdown', minutes: 0, time: '14:37' });
  assert.deepEqual(heroLead(['16:38'], TODAY, NOW), { kind: 'nextAt', time: '16:38' });
  assert.deepEqual(heroLead(['16:37'], TODAY, NOW), { kind: 'countdown', minutes: 120, time: '16:37' });
  assert.deepEqual(heroLead(['15:10'], TOMORROW, NOW), { kind: 'firstAt', time: '15:10' });
  assert.deepEqual(heroLead(['09:00', '11:00'], TODAY, NOW), { kind: 'none' });
});

test('a row of a cinema lists the times that started today apart, and shows at most six places', () => {
  // As HomeModel.SplitTimes on the server: the script keeps the row right while the page stays open.
  assert.deepEqual(splitTimes(['14:10', '14:15', '18:00'], TODAY, NOW), { shown: [2], started: ['14:10', '14:15'], more: 0 });
  assert.deepEqual(splitTimes(['14:10', '18:00'], TOMORROW, NOW), { shown: [0, 1], started: [], more: 0 });
  const six = ['15:00', '16:00', '17:00', '18:00', '19:00', '20:00'];
  assert.deepEqual(splitTimes(six, TODAY, NOW), { shown: [0, 1, 2, 3, 4, 5], started: [], more: 0 });
  assert.deepEqual(splitTimes([...six, '21:00'], TODAY, NOW), { shown: [0, 1, 2, 3, 4], started: [], more: 2 });
  assert.deepEqual(splitTimes(['14:00', ...six], TODAY, NOW).more, 0);
});

test('the hero turns every 6 seconds, never with reduced motion, and stops when paused, hovered, focused or hidden', () => {
  const free = { reducedMotion: false, paused: false, hovered: false, focused: false, hidden: false };
  assert.equal(ROTATION_MS, 6000);
  assert.equal(rotates(free), true);
  for (const key of Object.keys(free)) assert.equal(rotates({ ...free, [key]: true }), false, key);
});

test('a card of "Tra poco" counts the minutes to its time and goes once it has started', () => {
  const now = { date: '2026-09-22', minutes: 14 * 60 + 37 };
  assert.equal(soonMinutes('15:20', now), 43);
  assert.equal(soonMinutes('14:37', now), 0);
  assert.equal(soonMinutes('14:36', now), null);
});

test('only web addresses are used as ticket links', () => {
  assert.equal(webUrl('https://example.test/a'), 'https://example.test/a');
  assert.equal(webUrl('HTTP://example.test'), 'HTTP://example.test');
  assert.equal(webUrl('javascript:alert(1)'), null);
  assert.equal(webUrl('/relative'), null);
  assert.equal(webUrl(null), null);
  const unsafe = buildCatalog([cinema('uno', 'Cinema Uno', 'Perugia')], [film(1, 'Alba')], [showing(1, 'uno', TODAY, ['20:00'], { sourceUrl: 'javascript:alert(1)' })]);
  assert.equal(unsafe.showings[0].sourceUrl, null);
});

test('a title in capital letters is shown in sentence case', () => {
  assert.equal(displayTitle('SE DOMANI NON TORNO'), 'Se domani non torno');
  assert.equal(displayTitle("L'AMORE È CIECO"), "L'amore è cieco");
  assert.equal(displayTitle('DUNE: PARTE III'), 'Dune: Parte III');
  assert.equal(displayTitle('ROCKY IV'), 'Rocky IV');
  assert.equal(displayTitle('IO VI AMO'), 'Io vi amo');
  assert.equal(displayTitle('GODZILLA 3D - LA FINE'), 'Godzilla 3D - La fine');
  assert.equal(displayTitle('M.A.S.H.'), 'M.A.S.H.');
});

test('a title with small letters is left as it is', () => {
  assert.equal(displayTitle('HEXE: il Regno delle Streghe'), 'HEXE: il Regno delle Streghe');
  assert.equal(displayTitle('Wild Horse Nine'), 'Wild Horse Nine');
  assert.equal(displayTitle('M'), 'M');
  assert.equal(displayTitle(''), '');
});

test('a poster is cropped only within 10% of 2:3', () => {
  assert.equal(fitsCover(200, 300), true);
  assert.equal(fitsCover(220, 300), true); // 0.733, 10% wider
  assert.equal(fitsCover(180, 300), true); // 0.6, 10% narrower
  assert.equal(fitsCover(225, 300), false);
  assert.equal(fitsCover(175, 300), false);
  assert.equal(fitsCover(300, 300), false);
  assert.equal(fitsCover(0, 0), false);
});

test('cinemas are found by name or city', () => {
  const cinemas = [cinema('uno', 'Cinema Uno', 'Perugia'), cinema('due', 'Cinema Due', 'Terni'), cinema('tre', 'Cinema Tre', 'Foligno')];
  assert.deepEqual(searchCinemas(cinemas, 'terni').map((c) => c.slug), ['due']);
  assert.deepEqual(searchCinemas(cinemas, 'cinema').map((c) => c.slug), ['due', 'tre', 'uno']);
  assert.deepEqual(searchCinemas(cinemas, 'c'), []);
});
