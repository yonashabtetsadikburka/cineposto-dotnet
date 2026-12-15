// Film page: the server draws it (src/CinePosto.Web/Pages/Film.cshtml), filters and order included. This module only
// adds "read more" to a long synopsis, the share button, and keeps the states of the start times right while the page
// stays open: one "next" ticket for the whole page, the first one still to come.
import { t } from './i18n.js';
import { romeNow } from './dates.js';
import { bindPosterFit } from './poster.js';
import { minutesOf } from './home.js';

const CLOCK_CHECK_MS = 15 * 1000;

/**
 * The states of all the start times of the page, given in the order of the page: 'past' today once gone by, else
 * 'later'; the earliest one still to come is 'next' (today only). Ties go to the first one in the page.
 */
export function pageStates(times, date, now) {
  const states = times.map((time) => (date === now.date && minutesOf(time) < now.minutes ? 'past' : 'later'));
  if (date !== now.date) return states;
  let best = -1;
  states.forEach((state, i) => {
    if (state === 'later' && (best < 0 || minutesOf(times[i]) < minutesOf(times[best]))) best = i;
  });
  if (best >= 0) states[best] = 'next';
  return states;
}

/** "1 ora e 23 minuti", "45 minuti", "2 ore", with the texts of the page (as FilmModel.Duration). */
export function durationText(minutes, translate = t) {
  const hours = Math.floor(minutes / 60);
  const rest = minutes % 60;
  const h = hours > 0 ? translate('film.hours', { count: hours }) : null;
  const m = rest > 0 || hours === 0 ? translate('film.minutesWord', { count: rest }) : null;
  return h && m ? translate('film.durationBoth', { hours: h, minutes: m }) : (h ?? m);
}

const STATE_LABEL_KEYS = { next: 'ticket.next', past: 'ticket.past' };

function paintTickets(root, date, now) {
  const tickets = [...root.querySelectorAll('[data-film-tickets] a.ticket[data-time]')];
  const states = pageStates(tickets.map((a) => a.dataset.time), date, now);
  tickets.forEach((ticket, i) => {
    ticket.classList.remove('is-next', 'is-later', 'is-past');
    ticket.classList.add(`is-${states[i]}`);
    const state = STATE_LABEL_KEYS[states[i]];
    const label = state ? `${ticket.dataset.base}, ${t(state)}` : ticket.dataset.base;
    ticket.setAttribute('aria-label', ticket.dataset.buy ? `${label}, ${ticket.dataset.buy}` : label);
  });

  // The gold line follows the next ticket; with nothing left today it goes away.
  const lead = root.querySelector('[data-film-lead]');
  if (!lead || date !== now.date) return;
  const next = tickets[states.indexOf('next')];
  if (!next) {
    lead.hidden = true;
    return;
  }
  const minutes = minutesOf(next.dataset.time) - now.minutes;
  const cinema = next.closest('.film-cinema')?.querySelector('.film-cinema-name')?.textContent.trim() ?? lead.dataset.cinema;
  lead.textContent = minutes === 0
    ? t('home.leadNow', { cinema })
    : t('film.leadIn', { duration: durationText(minutes), cinema });
}

function bindReadMore(root) {
  const button = root.querySelector('[data-read-more]');
  const text = root.querySelector('#synopsis');
  if (!button || !text) return;
  text.classList.add('is-folded');
  // Only a text that is really cut gets the button.
  if (text.scrollHeight <= text.clientHeight + 2) {
    text.classList.remove('is-folded');
    return;
  }
  button.hidden = false;
  button.addEventListener('click', () => {
    const open = text.classList.toggle('is-folded') === false;
    button.setAttribute('aria-expanded', String(open));
    button.textContent = open ? button.dataset.less : button.dataset.more;
  });
}

function bindShare(root) {
  const button = root.querySelector('[data-share]');
  const status = root.querySelector('.share-status');
  if (!button) return;
  const url = location.origin + location.pathname;
  if (!navigator.share && !navigator.clipboard) return;
  button.hidden = false;
  button.addEventListener('click', async () => {
    try {
      if (navigator.share) await navigator.share({ title: document.title, url });
      else {
        await navigator.clipboard.writeText(url);
        status.textContent = t('film.shared');
      }
    } catch { /* the visitor closed the share sheet */ }
  });
}

/** Starts the film page drawn by the server. `root` is its element (#view), which carries the day in data-date. */
export function enhanceFilm(root) {
  const date = root.dataset.date;
  bindPosterFit(root);
  bindReadMore(root);
  bindShare(root);

  let stamp = '';
  const tick = () => {
    if (document.hidden || !date) return;
    const now = romeNow();
    const next = `${now.date} ${now.minutes}`;
    if (next === stamp) return;
    stamp = next;
    paintTickets(root, date, now);
  };
  tick();
  setInterval(tick, CLOCK_CHECK_MS);
  document.addEventListener('visibilitychange', tick);
}
