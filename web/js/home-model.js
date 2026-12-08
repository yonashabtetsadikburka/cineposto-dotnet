// The home page as data: what is on a day, the state of every start time and the featured films.
// No DOM and no translations here, so every rule can be tested in Node.
import { isOriginalLanguage } from './cinema-theme.js';

export const FEATURED_LIMIT = 5;
export const GRID_TICKETS = 3;
export const HERO_ROWS = 3;
export const HERO_TICKETS = 4;
/** Up to this many minutes the hero counts down. Further away it names the time. */
export const COUNTDOWN_LIMIT_MINUTES = 120;

export function minutesOf(time) {
  const [hours, minutes] = time.split(':').map(Number);
  return hours * 60 + minutes;
}

/**
 * 'past' for a start time of today that has gone by. On any other day every time is 'later'.
 * `now` is the date and the minutes since midnight in Rome (dates.js, romeNow).
 */
export function ticketState(time, date, now) {
  return date === now.date && minutesOf(time) < now.minutes ? 'past' : 'later';
}

/** Marks the first ticket that has not started as 'next'. Only today has a next showing. */
export function markNext(tickets, date, now) {
  if (date !== now.date) return tickets;
  const index = tickets.findIndex((ticket) => ticket.state === 'later');
  return tickets.map((ticket, i) => (i === index ? { ...ticket, state: 'next' } : ticket));
}

const withState = (times, date, now) => times.map((item) => ({ ...item, state: ticketState(item.time, date, now) }));

const byText = (locale, textOf) => (a, b) => textOf(a).localeCompare(textOf(b), locale);

// The start times of one film in one cinema on one day. A time listed by two showings (two rooms or formats)
// appears once: it keeps the first ticket address, and is in the original language only if both showings are.
function mergeTimes(showings) {
  const merged = new Map();
  for (const showing of showings) {
    const vo = isOriginalLanguage(showing);
    for (const time of showing.times) {
      const known = merged.get(time);
      if (!known) {
        merged.set(time, { time, url: showing.sourceUrl ?? null, vo });
      } else {
        known.url ??= showing.sourceUrl ?? null;
        known.vo = known.vo && vo;
      }
    }
  }
  return [...merged.values()].sort((a, b) => a.time.localeCompare(b.time));
}

/** The films of a day, each with the cinemas that show it and their start times. An empty `city` means all. */
export function dayProgramme(catalog, date, city = '') {
  const films = new Map();
  for (const showing of catalog.showings) {
    if (showing.date !== date || (city && catalog.cinema(showing.cinemaSlug)?.city !== city)) continue;
    if (!films.has(showing.filmId)) films.set(showing.filmId, new Map());
    const cinemas = films.get(showing.filmId);
    if (!cinemas.has(showing.cinemaSlug)) cinemas.set(showing.cinemaSlug, []);
    cinemas.get(showing.cinemaSlug).push(showing);
  }

  return [...films.entries()]
    .map(([filmId, cinemas]) => {
      const rows = [...cinemas.entries()]
        .map(([slug, list]) => ({ cinema: catalog.cinema(slug), times: mergeTimes(list) }))
        .filter((row) => row.times.length);
      const all = rows.flatMap((row) => row.times);
      return { film: catalog.film(filmId), rows, allVo: all.length > 0 && all.every((item) => item.vo) };
    })
    .filter((entry) => entry.rows.length);
}

/**
 * One card per film. It shows the next start times, once each whatever the number of cinemas that have them;
 * times that have gone by are left out. Films with nothing left today go last, then by title.
 */
export function gridCards(programme, date, now, locale = 'it') {
  return programme
    .map(({ film, rows, allVo }) => {
      const times = new Map();
      for (const { time, vo } of rows.flatMap((row) => row.times)) {
        times.set(time, { time, vo: vo && (times.get(time)?.vo ?? true) });
      }
      const upcoming = withState([...times.values()].sort((a, b) => a.time.localeCompare(b.time)), date, now)
        .filter((item) => item.state !== 'past');
      return {
        film,
        cinemaCount: rows.length,
        allVo,
        tickets: markNext(upcoming.slice(0, GRID_TICKETS), date, now),
        more: Math.max(0, upcoming.length - GRID_TICKETS),
        finished: upcoming.length === 0,
      };
    })
    .sort((a, b) => (a.finished - b.finished) || a.film.title.localeCompare(b.film.title, locale));
}

/**
 * One block per cinema of the city, with a row per film. No ticket is marked as next here. A cinema with
 * nothing on the day comes last, with the next day that has something.
 */
export function cinemaBlocks(catalog, programme, date, now, city = '', locale = 'it') {
  return catalog.cinemas
    .filter((cinema) => !city || cinema.city === city)
    .map((cinema) => {
      const films = programme
        .flatMap(({ film, rows }) => {
          const row = rows.find((candidate) => candidate.cinema.slug === cinema.slug);
          if (!row) return [];
          return [{ film, tickets: withState(row.times, date, now), allVo: row.times.every((item) => item.vo) }];
        })
        .sort(byText(locale, (entry) => entry.film.title));
      const nextDate = films.length ? null : catalog.dates.find((day) => day > date
        && catalog.showingsOfCinema(cinema.slug).some((showing) => showing.date === day && showing.times.length)) ?? null;
      return { cinema, films, nextDate };
    })
    .sort((a, b) => ((a.films.length === 0) - (b.films.length === 0)) || a.cinema.name.localeCompare(b.cinema.name, locale));
}

/**
 * The featured films of a day: most screenings (a start time in a cinema) still to start, then most cinemas,
 * then title. When nothing is left to start, all the screenings of the day are counted.
 */
export function featuredFilms(programme, date, now, locale = 'it', limit = FEATURED_LIMIT) {
  const counted = programme.map((entry) => {
    const times = entry.rows.flatMap((row) => row.times);
    return {
      entry,
      total: times.length,
      upcoming: times.filter((item) => ticketState(item.time, date, now) !== 'past').length,
    };
  });
  const anyUpcoming = counted.some((item) => item.upcoming > 0);
  const score = (item) => (anyUpcoming ? item.upcoming : item.total);
  return counted
    .filter((item) => score(item) > 0)
    .sort((a, b) => score(b) - score(a)
      || b.entry.rows.length - a.entry.rows.length
      || a.entry.film.title.localeCompare(b.entry.film.title, locale))
    .slice(0, limit)
    .map((item) => item.entry);
}

// The sentence above the tickets of the hero.
function heroLead(rows, hasUpcoming, date, now) {
  if (!hasUpcoming) return { kind: 'none' };
  const cinema = rows[0].cinema.name;
  const { time } = rows[0].tickets[0];
  if (date !== now.date) return { kind: 'firstAt', time, cinema };
  const minutes = minutesOf(time) - now.minutes;
  return minutes <= COUNTDOWN_LIMIT_MINUTES ? { kind: 'countdown', minutes, cinema } : { kind: 'nextAt', time, cinema };
}

/**
 * The hero of one film: up to three cinemas, the one that starts first on top, with their next start times.
 * When nothing is left to start, the times of the day are shown as already started.
 */
export function heroModel(entry, date, now, locale = 'it') {
  const rows = entry.rows.map((row) => ({ cinema: row.cinema, tickets: withState(row.times, date, now) }));
  const open = rows
    .map((row) => ({ ...row, tickets: row.tickets.filter((ticket) => ticket.state !== 'past') }))
    .filter((row) => row.tickets.length);
  const shown = (open.length ? open : rows)
    .sort((a, b) => a.tickets[0].time.localeCompare(b.tickets[0].time) || a.cinema.name.localeCompare(b.cinema.name, locale))
    .slice(0, HERO_ROWS)
    .map((row) => ({ cinema: row.cinema, tickets: row.tickets.slice(0, HERO_TICKETS) }));
  if (open.length) shown[0] = { ...shown[0], tickets: markNext(shown[0].tickets, date, now) };
  return { rows: shown, lead: heroLead(shown, open.length > 0, date, now), cinemaCount: entry.rows.length };
}
