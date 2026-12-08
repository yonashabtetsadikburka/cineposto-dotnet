// The rules of the home: time states, cards, cinema blocks, featured films, titles, posters.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadLanguage } from '../js/i18n.js';
import { buildCatalog } from '../js/data.js';
import {
  ticketState, markNext, dayProgramme, gridCards, cinemaBlocks, featuredFilms, heroModel, minutesOf,
} from '../js/home-model.js';
import { ticketLabel, ticketHtml, moreTicketHtml } from '../js/tickets.js';
import { displayTitle } from '../js/titles.js';
import { fitsCover } from '../js/poster.js';
import { isOriginalLanguage } from '../js/cinema-theme.js';
import { searchCinemas } from '../js/search.js';
import { webUrl } from '../js/util.js';
import { getCity, setCity, onCityChange } from '../js/city.js';

const loader = async (language) => JSON.parse(readFileSync(new URL(`../i18n/${language}.json`, import.meta.url), 'utf8'));

const TODAY = '2026-11-28';
const TOMORROW = '2026-11-29';
// 14:37 in Rome, as in the mockup.
const NOW = { date: TODAY, minutes: minutesOf('14:37') };

const cinema = (slug, name, city) => ({ slug, name, city, address: '', region: 'Umbria', latitude: 43, longitude: 12, website: null });
const film = (id, title, extra = {}) => ({ id, title, originalTitle: null, poster: null, backdrop: null, description: null, director: null, durationMinutes: 100, genres: [], ...extra });
const showing = (filmId, cinemaSlug, date, times, extra = {}) => ({ filmId, cinemaSlug, date, times, screen: null, language: 'ITA', sourceUrl: null, sessionAttributes: [], ...extra });

const catalog = buildCatalog(
  [cinema('uno', 'Cinema Uno', 'Perugia'), cinema('due', 'Cinema Due', 'Terni'), cinema('tre', 'Cinema Tre', 'Foligno')],
  [film(1, 'Alba'), film(2, 'Brezza'), film(3, 'Cielo'), film(4, 'Duna')],
  [
    showing(1, 'uno', TODAY, ['14:10', '15:20', '19:00', '21:30'], { sourceUrl: 'https://example.test/uno/alba' }),
    showing(1, 'due', TODAY, ['15:20', '17:00']),
    showing(2, 'uno', TODAY, ['16:00'], { language: 'VOST' }),
    showing(3, 'due', TODAY, ['09:00', '11:00']),
    showing(4, 'uno', TOMORROW, ['15:10']),
    showing(4, 'due', TOMORROW, ['18:00']),
    showing(1, 'tre', TOMORROW, ['20:00']),
  ],
);

test('a start time is past only today and only once it has gone by', () => {
  assert.equal(ticketState('14:10', TODAY, NOW), 'past');
  assert.equal(ticketState('14:37', TODAY, NOW), 'later');
  assert.equal(ticketState('00:10', TOMORROW, NOW), 'later');
  assert.equal(ticketState('00:10', '2026-09-22', NOW), 'later');
});

test('only today has a next showing: the first one that has not started', () => {
  const tickets = [{ state: 'past' }, { state: 'later' }, { state: 'later' }];
  assert.deepEqual(markNext(tickets, TODAY, NOW).map((t) => t.state), ['past', 'next', 'later']);
  assert.deepEqual(markNext(tickets, TOMORROW, NOW).map((t) => t.state), ['past', 'later', 'later']);
});

test('a grid card shows the next three start times once each, and counts the others', () => {
  const cards = gridCards(dayProgramme(catalog, TODAY), TODAY, NOW);
  const alba = cards.find((c) => c.film.id === 1);
  assert.deepEqual(alba.tickets.map((t) => `${t.time} ${t.state}`), ['15:20 next', '17:00 later', '19:00 later']);
  assert.equal(alba.more, 1);
  assert.equal(alba.cinemaCount, 2);
  assert.equal(alba.finished, false);
  assert.equal(alba.allVo, false);
});

test('films with nothing left today go last; a film all in the original language is flagged', () => {
  const cards = gridCards(dayProgramme(catalog, TODAY), TODAY, NOW);
  assert.deepEqual(cards.map((c) => c.film.title), ['Alba', 'Brezza', 'Cielo']);
  assert.equal(cards[2].finished, true);
  assert.deepEqual(cards[2].tickets, []);
  assert.equal(cards[1].allVo, true);
});

test('on another day no start time is past or next', () => {
  const cards = gridCards(dayProgramme(catalog, TOMORROW), TOMORROW, NOW);
  const states = cards.flatMap((c) => c.tickets.map((t) => t.state));
  assert.deepEqual([...new Set(states)], ['later']);
});

test('the city filter keeps only the showings of its cinemas', () => {
  const programme = dayProgramme(catalog, TODAY, 'Terni');
  assert.deepEqual(programme.map((e) => e.film.title).sort(), ['Alba', 'Cielo']);
  assert.equal(programme.find((e) => e.film.id === 1).rows.length, 1);
});

test('cinema blocks never mark a next ticket, and show past ones', () => {
  const blocks = cinemaBlocks(catalog, dayProgramme(catalog, TODAY), TODAY, NOW);
  assert.deepEqual(blocks.map((b) => b.cinema.slug), ['due', 'uno', 'tre']);
  const states = blocks.flatMap((b) => b.films.flatMap((f) => f.tickets.map((t) => t.state)));
  assert.ok(states.includes('past') && !states.includes('next'));
});

test('a cinema with nothing on the day comes last and points to its next day', () => {
  const blocks = cinemaBlocks(catalog, dayProgramme(catalog, TODAY), TODAY, NOW);
  const tre = blocks.at(-1);
  assert.deepEqual(tre.films, []);
  assert.equal(tre.nextDate, TOMORROW);
});

test('two showings with the same time become one ticket that keeps the ticket address', () => {
  const twice = buildCatalog([cinema('uno', 'Cinema Uno', 'Perugia')], [film(1, 'Alba')], [
    showing(1, 'uno', TODAY, ['18:00'], { language: 'ENG' }),
    showing(1, 'uno', TODAY, ['18:00'], { sourceUrl: 'https://example.test/b' }),
  ]);
  const [entry] = dayProgramme(twice, TODAY);
  assert.deepEqual(entry.rows[0].times, [{ time: '18:00', url: 'https://example.test/b', vo: false }]);
});

test('a showing without start times does not put its film on the day', () => {
  const empty = buildCatalog([cinema('uno', 'Cinema Uno', 'Perugia')], [film(1, 'Alba')], [showing(1, 'uno', TODAY, [])]);
  assert.deepEqual(dayProgramme(empty, TODAY), []);
});

test('featured films: most screenings still to start, then most cinemas, then title', () => {
  // Alba has 5 screenings left (3 in uno, 2 in due), Brezza 1, Cielo none.
  const featured = featuredFilms(dayProgramme(catalog, TODAY), TODAY, NOW);
  assert.deepEqual(featured.map((e) => e.film.title), ['Alba', 'Brezza']);
  // Tomorrow Duna has two screenings in two cinemas and Alba one.
  assert.deepEqual(featuredFilms(dayProgramme(catalog, TOMORROW), TOMORROW, NOW).map((e) => e.film.title), ['Duna', 'Alba']);
});

test('late in the day all the screenings of the day are counted', () => {
  const night = { date: TODAY, minutes: minutesOf('23:30') };
  const featured = featuredFilms(dayProgramme(catalog, TODAY), TODAY, night);
  assert.deepEqual(featured.map((e) => e.film.title), ['Alba', 'Cielo', 'Brezza']);
});

test('featured films stop at five', () => {
  const films = Array.from({ length: 8 }, (_, i) => film(i + 1, `Film ${i + 1}`));
  const many = buildCatalog([cinema('uno', 'Cinema Uno', 'Perugia')], films, films.map((f) => showing(f.id, 'uno', TOMORROW, ['20:00'])));
  assert.equal(featuredFilms(dayProgramme(many, TOMORROW), TOMORROW, NOW).length, 5);
});

test('the hero puts the cinema that starts first on top and marks one next ticket', () => {
  const [alba] = featuredFilms(dayProgramme(catalog, TODAY), TODAY, NOW);
  const hero = heroModel(alba, TODAY, NOW);
  // Both cinemas start at 15:20: the name decides.
  assert.deepEqual(hero.rows.map((r) => r.cinema.slug), ['due', 'uno']);
  assert.deepEqual(hero.rows.map((r) => r.tickets.map((t) => t.state)), [['next', 'later'], ['later', 'later', 'later']]);
  assert.deepEqual(hero.lead, { kind: 'countdown', minutes: 43, cinema: 'Cinema Due' });
  assert.equal(hero.cinemaCount, 2);
});

test('the hero names the time when the next showing is more than two hours away', () => {
  const morning = { date: TODAY, minutes: minutesOf('08:00') };
  const [entry] = dayProgramme(catalog, TODAY).filter((e) => e.film.id === 2);
  assert.deepEqual(heroModel(entry, TODAY, morning).lead, { kind: 'nextAt', time: '16:00', cinema: 'Cinema Uno' });
});

test('the hero of another day names the first showing and has no next ticket', () => {
  const [duna] = featuredFilms(dayProgramme(catalog, TOMORROW), TOMORROW, NOW);
  const hero = heroModel(duna, TOMORROW, NOW);
  assert.deepEqual(hero.lead, { kind: 'firstAt', time: '15:10', cinema: 'Cinema Uno' });
  assert.ok(hero.rows.every((r) => r.tickets.every((t) => t.state === 'later')));
});

test('the hero of a film that is over shows its times as started', () => {
  const [cielo] = dayProgramme(catalog, TODAY).filter((e) => e.film.id === 3);
  const hero = heroModel(cielo, TODAY, NOW);
  assert.deepEqual(hero.lead, { kind: 'none' });
  assert.deepEqual(hero.rows[0].tickets.map((t) => t.state), ['past', 'past']);
});

test('the accessible name of a ticket says its state and its language', async () => {
  await loadLanguage('it', loader);
  assert.equal(ticketLabel({ time: '15:10', state: 'next' }), '15:10, prossimo spettacolo');
  assert.equal(ticketLabel({ time: '14:10', state: 'past' }), '14:10, già iniziato');
  assert.equal(ticketLabel({ time: '20:30', state: 'later', vo: true }), '20:30, lingua originale');
  assert.equal(ticketLabel({ time: '20:30', state: 'later' }), '20:30');
});

test('a ticket is a link, and its address is escaped', async () => {
  await loadLanguage('it', loader);
  const html = ticketHtml({ time: '15:10', state: 'next', vo: true }, { href: 'https://example.test/?a="1"', external: true, markVo: true });
  assert.match(html, /^<a class="ticket is-next" href="https:\/\/example\.test\/\?a=&quot;1&quot;" target="_blank" rel="noopener"/);
  assert.match(html, /<span class="ticket-vo" aria-hidden="true">VO<\/span>/);
  assert.match(moreTicketHtml(4, { href: '#/film?id=1' }), /aria-label="Altri 4 orari"[^>]*>\+4</);
  assert.match(moreTicketHtml(1, { href: '#/film?id=1' }), /aria-label="Altro 1 orario"/);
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

test('original language is read from the language and from the attributes', () => {
  assert.equal(isOriginalLanguage({ language: 'VOST' }), true);
  assert.equal(isOriginalLanguage({ language: 'Lingua originale' }), true);
  assert.equal(isOriginalLanguage({ language: 'ENG', sessionAttributes: [] }), true);
  assert.equal(isOriginalLanguage({ language: null, sessionAttributes: ['3D', 'VOST'] }), true);
  assert.equal(isOriginalLanguage({ language: 'Italiano', sessionAttributes: ['Italiano', '2D'] }), false);
  assert.equal(isOriginalLanguage({ language: null }), false);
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
  assert.deepEqual(searchCinemas(catalog.cinemas, 'terni').map((c) => c.slug), ['due']);
  assert.deepEqual(searchCinemas(catalog.cinemas, 'cinema').map((c) => c.slug), ['due', 'tre', 'uno']);
  assert.deepEqual(searchCinemas(catalog.cinemas, 'c'), []);
});

test('the chosen city is shared and tells its listeners only about changes', () => {
  const seen = [];
  const stop = onCityChange((city) => seen.push(city));
  setCity('Perugia');
  setCity('Perugia');
  setCity('');
  stop();
  setCity('Terni');
  assert.deepEqual(seen, ['Perugia', '']);
  assert.equal(getCity(), 'Terni');
  setCity('');
});
