// Home and page of a cinema: the server draws them (src/CinePosto.Web/Pages/Index.cshtml, Cinema.cshtml). This module
// only adds what needs the browser:
// the slides of the hero (dots, rotation, pause), the close button of the notice, and the states of the start times,
// which change while the page stays open ("later" becomes "past", the next showing moves on, the countdowns count).
import { t } from './i18n.js';
import { romeNow } from './dates.js';
import { bindPosterFit } from './poster.js';

const CLOCK_CHECK_MS = 15 * 1000;
/** The hero shows the next film after this long, unless it is paused or motion is reduced. */
export const ROTATION_MS = 6 * 1000;
/** Up to this many minutes the hero counts down. Further away it names the time (as HomeModel on the server). */
export const COUNTDOWN_LIMIT_MINUTES = 120;

export function minutesOf(time) {
  const [hours, minutes] = time.split(':').map(Number);
  return hours * 60 + minutes;
}

// `date` is the day of all the times, or one day per time (a start after midnight is on the day after).
const dayOf = (date, i) => (Array.isArray(date) ? date[i] : date);

/**
 * The state of each start time of a group, in order: 'past' for a time of today that has gone by, else 'later'. In a
 * group that marks its next showing, the first time that has not started is 'next'. Another day has no past or next.
 */
export function ticketStates(times, date, now, { markNext = false } = {}) {
  const states = times.map((time, i) => (dayOf(date, i) === now.date && minutesOf(time) < now.minutes ? 'past' : 'later'));
  if (markNext) {
    // The first time of today still to start; another day has no next.
    const index = states.findIndex((state, i) => state === 'later' && dayOf(date, i) === now.date);
    if (index >= 0 && states.slice(0, index).every((state) => state === 'past')) states[index] = 'next';
  }
  return states;
}

/**
 * The sentence of the hero for the next time of its first cinema, as the server writes it: a countdown within two
 * hours, else the time; on another day, the first showing; nothing left, the end of the day.
 */
export function heroLead(times, date, now) {
  const upcoming = times.filter((time) => !(date === now.date && minutesOf(time) < now.minutes));
  if (!upcoming.length) return { kind: 'none' };
  const time = upcoming[0];
  if (date !== now.date) return { kind: 'firstAt', time };
  const minutes = minutesOf(time) - now.minutes;
  return minutes <= COUNTDOWN_LIMIT_MINUTES ? { kind: 'countdown', minutes, time } : { kind: 'nextAt', time };
}

function leadText(lead, cinema) {
  if (lead.kind === 'none') return t('home.leadNone');
  if (lead.kind === 'firstAt') return t('home.leadFirstAt', { time: lead.time, cinema });
  if (lead.kind === 'nextAt') return t('home.leadNextAt', { time: lead.time, cinema });
  return lead.minutes === 0 ? t('home.leadNow', { cinema }) : t('home.leadCountdown', { count: lead.minutes, cinema });
}

/**
 * The start times of a row of a cinema, as HomeModel.SplitTimes on the server: on the day of `now` (Rome), those that
 * have started are only listed and do not count; of the others all are shown up to `limit`, else `limit` - 1 and a
 * "+N" ticket. Returns the indexes of the times shown, the times that started and N.
 */
export function splitTimes(times, date, now, limit = 6) {
  const started = [];
  const valid = [];
  times.forEach((time, index) => {
    if (dayOf(date, index) === now.date && minutesOf(time) < now.minutes) started.push(time);
    else valid.push(index);
  });
  const visible = valid.length > limit ? limit - 1 : valid.length;
  return { shown: valid.slice(0, visible), started, more: valid.length - visible };
}

const STATE_LABEL_KEYS = { next: 'ticket.next', past: 'ticket.past' };

// The real day of each ticket: its own data-date (a start after midnight is on the day after), else the day shown.
const datesOf = (tickets, date) => tickets.map((ticket) => ticket.dataset.date || date);

// The rows of the cinemas: a start time that has gone by leaves the grid for "N già iniziati", and the next hidden one
// takes its place.
function paintRows(root, date, now) {
  for (const row of root.querySelectorAll('[data-row-times]')) {
    const tickets = [...row.querySelectorAll('.ticket[data-time]')];
    const split = splitTimes(tickets.map((a) => a.dataset.time), datesOf(tickets, date), now, Number(row.dataset.limit) || 6);
    const shown = new Set(split.shown);
    tickets.forEach((ticket, i) => { ticket.hidden = !shown.has(i); });
    const more = row.querySelector('[data-more]');
    // The "+N" ticket is there only when the page had more than six times; it hides when they fit again.
    if (more) {
      more.hidden = split.more === 0;
      more.textContent = `+${split.more}`;
      more.setAttribute('aria-label', t('ticket.moreFilm', { count: Math.max(1, split.more) }));
    }
    const started = [...(row.dataset.started ? row.dataset.started.split(' ') : []), ...split.started];
    const box = row.querySelector('.started-times');
    const count = box?.querySelector('[data-started-count]');
    const list = box?.querySelector('[data-started-list]');
    if (box && count && list) {
      box.hidden = started.length === 0;
      count.textContent = t('cinema.startedCount', { count: started.length });
      list.replaceChildren(...started.map((time) => {
        const item = document.createElement('span');
        item.className = 'ticket is-started';
        item.textContent = time;
        return item;
      }));
    }
  }
}

/** The text of a card of "Tra poco": minutes to `time`, or null once it has started (the card then goes). */
export function soonMinutes(time, now) {
  const minutes = minutesOf(time) - now.minutes;
  return minutes < 0 ? null : minutes;
}

function paintSoon(root, now) {
  for (const line of root.querySelectorAll('[data-soon]')) {
    const minutes = soonMinutes(line.dataset.soon, now);
    const card = line.closest('.soon-card');
    if (minutes === null) {
      card.hidden = true;
      continue;
    }
    line.textContent = minutes === 0 ? t('home.soonNow') : t('home.soonIn', { count: minutes });
  }
  const section = root.querySelector('.section-soon');
  if (section) section.hidden = !section.querySelector('.soon-card:not([hidden])');
}

// Writes the states of every group of tickets, and the sentence of each slide of the hero.
function paintStates(root, date, now) {
  for (const group of root.querySelectorAll('.tickets')) {
    const tickets = [...group.querySelectorAll('.ticket[data-time]')];
    const states = ticketStates(tickets.map((a) => a.dataset.time), datesOf(tickets, date), now, { markNext: group.dataset.nextGroup === 'true' });
    tickets.forEach((ticket, i) => {
      ticket.classList.remove('is-next', 'is-later', 'is-past');
      ticket.classList.add(`is-${states[i]}`);
      // A plain time (no ticket page) carries its name in its own text, which the row hides once it has started.
      if (!ticket.dataset.base) return;
      const state = STATE_LABEL_KEYS[states[i]];
      const label = state ? `${ticket.dataset.base}, ${t(state)}` : ticket.dataset.base;
      ticket.setAttribute('aria-label', ticket.dataset.buy ? `${label}, ${ticket.dataset.buy}` : label);
    });
  }
  for (const slide of root.querySelectorAll('.hero-slide')) {
    const lead = slide.querySelector('[data-lead]');
    const first = slide.querySelector('.tickets[data-next-group="true"]');
    if (!lead || !first) continue;
    const value = heroLead([...first.querySelectorAll('a.ticket[data-time]')].map((a) => a.dataset.time), date, now);
    lead.textContent = leadText(value, lead.dataset.cinema);
    lead.classList.toggle('is-countdown', value.kind === 'countdown');
  }
}

/**
 * Whether the hero turns by itself: never with reduced motion or when the visitor paused it; not while the pointer is
 * on it, the focus is in it, or the page is hidden.
 */
export function rotates({ reducedMotion, paused, hovered, focused, hidden }) {
  return !reducedMotion && !paused && !hovered && !focused && !hidden;
}

function bindCarousel(root) {
  const hero = root.querySelector('.hero');
  const slides = [...root.querySelectorAll('.hero-slide')];
  const dots = root.querySelector('.hero-dots');
  if (!hero || slides.length < 2 || !dots) return;
  dots.hidden = false;
  const dotButtons = [...dots.querySelectorAll('[data-slide]')];
  const pause = dots.querySelector('[data-hero-pause]');
  const live = hero.querySelector('.hero-slides');
  const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
  const state = { paused: false, hovered: false, focused: false };
  let current = 0;
  let timer = null;

  const show = (index) => {
    current = (index + slides.length) % slides.length;
    slides.forEach((slide, i) => { slide.hidden = i !== current; });
    dotButtons.forEach((dot, i) => {
      if (i === current) dot.setAttribute('aria-current', 'true');
      else dot.removeAttribute('aria-current');
    });
    bindPosterFit(slides[current]);
  };

  // The timer runs only while the hero may turn. A turn by itself is not announced; a choice of the visitor is.
  const update = () => {
    const on = rotates({ reducedMotion: motion.matches, ...state, hidden: document.hidden });
    if (live) live.setAttribute('aria-live', on ? 'off' : 'polite');
    if (on && !timer) timer = setInterval(() => show(current + 1), ROTATION_MS);
    if (!on && timer) { clearInterval(timer); timer = null; }
    if (pause) pause.hidden = motion.matches;
  };

  dotButtons.forEach((dot, i) => dot.addEventListener('click', () => {
    show(i);
    // A choice restarts the wait, so the film chosen stays its full time.
    if (timer) { clearInterval(timer); timer = null; }
    update();
  }));
  if (pause) {
    pause.addEventListener('click', () => {
      state.paused = !state.paused;
      pause.setAttribute('aria-pressed', String(state.paused));
      update();
    });
  }
  hero.addEventListener('mouseenter', () => { state.hovered = true; update(); });
  hero.addEventListener('mouseleave', () => { state.hovered = false; update(); });
  hero.addEventListener('focusin', () => { state.focused = true; update(); });
  hero.addEventListener('focusout', (e) => {
    if (hero.contains(e.relatedTarget)) return;
    state.focused = false;
    update();
  });
  document.addEventListener('visibilitychange', update);
  motion.addEventListener('change', update);
  update();
}

/** Starts the home drawn by the server. `root` is its element (#view), which carries the day in data-date. */
export function enhanceHome(root) {
  bindCarousel(root);

  const notice = root.querySelector('[data-close-notice]');
  if (notice) {
    notice.hidden = false;
    notice.addEventListener('click', () => notice.closest('.stale-banner')?.remove());
  }
  enhanceSchedule(root);
}

/**
 * Keeps the start times of a page drawn by the server right while it stays open: the home, or the page of a cinema.
 * `root` carries the day shown in data-date; without one there is nothing to keep.
 */
export function enhanceSchedule(root) {
  const date = root.dataset.date;
  bindPosterFit(root);
  if (!date) return;

  let stamp = '';
  const tick = () => {
    if (document.hidden) return;
    const now = romeNow();
    const next = `${now.date} ${now.minutes}`;
    if (next === stamp) return;
    stamp = next;
    paintStates(root, date, now);
    paintRows(root, date, now);
    paintSoon(root, now);
  };
  tick();
  setInterval(tick, CLOCK_CHECK_MS);
  document.addEventListener('visibilitychange', tick);
}
