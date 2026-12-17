// Film page: the server draws it (src/CinePosto.Web/Pages/Film.cshtml), filters and order included. This module only
// adds "read more" to a long synopsis, the share button, and keeps the states of the start times right while the page
// stays open: one "next" ticket for the whole page, the first one still to come.
import { t } from './i18n.js';
import { romeNow } from './dates.js';
import { bindPosterFit } from './poster.js';
import { minutesOf } from './home.js';
import { scrollBehavior } from './util.js';

const CLOCK_CHECK_MS = 15 * 1000;

/**
 * The states of all the start times of the page, given in the order of the page: 'past' today once gone by, else
 * 'later'; the earliest one still to come is 'next' (today only). On a tie it goes to the nearest cinema, as the
 * server chooses (`distances`, in km, in the order of the times; unknown counts as 0), then to the first in the page.
 */
export function pageStates(times, date, now, distances = []) {
  const states = times.map((time) => (date === now.date && minutesOf(time) < now.minutes ? 'past' : 'later'));
  if (date !== now.date) return states;
  const km = (i) => distances[i] ?? 0;
  let best = -1;
  states.forEach((state, i) => {
    if (state !== 'later') return;
    const earlier = best < 0 || minutesOf(times[i]) < minutesOf(times[best]);
    const nearer = best >= 0 && minutesOf(times[i]) === minutesOf(times[best]) && km(i) < km(best);
    if (earlier || nearer) best = i;
  });
  if (best >= 0) states[best] = 'next';
  return states;
}

// A time that has started is not a link any more (as the server draws it): the same face, grey, and its state in words.
function retire(ticket, label) {
  const done = document.createElement('span');
  done.className = ticket.className;
  for (const key of ['time', 'base']) done.dataset[key] = ticket.dataset[key];
  const face = document.createElement('span');
  face.className = 'ticket-face';
  face.setAttribute('aria-hidden', 'true');
  for (const node of ticket.childNodes) face.append(node.cloneNode(true));
  const words = document.createElement('span');
  words.className = 'sr-only';
  words.textContent = label;
  done.append(face, words);
  ticket.replaceWith(done);
  return done;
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
  const tickets = [...root.querySelectorAll('[data-film-tickets] .ticket[data-time]')];
  const distances = tickets.map((ticket) => Number(ticket.closest('[data-km]')?.dataset.km ?? 0));
  const states = pageStates(tickets.map((a) => a.dataset.time), date, now, distances);
  tickets.forEach((ticket, i) => {
    ticket.classList.remove('is-next', 'is-later', 'is-past');
    ticket.classList.add(`is-${states[i]}`);
    const state = STATE_LABEL_KEYS[states[i]];
    const label = state ? `${ticket.dataset.base}, ${t(state)}` : ticket.dataset.base;
    if (states[i] === 'past') {
      if (ticket.tagName === 'A') tickets[i] = retire(ticket, label);
      return;
    }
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

/**
 * The address of the privacy-enhanced player for a YouTube video id, or null when it is not one. It starts playing:
 * it is only loaded after the visitor pressed "Riproduci".
 */
export function trailerSrc(key) {
  if (typeof key !== 'string' || !/^[A-Za-z0-9_-]{11}$/.test(key)) return null;
  return `https://www.youtube-nocookie.com/embed/${key}?autoplay=1&rel=0&playsinline=1`;
}

/** True when a box is all in view: below what stays fixed at the top of the window, above its bottom edge. */
export function isInView({ top, bottom }, fixedTop, windowHeight) {
  return top >= fixedTop && bottom <= windowHeight;
}

// Brings an opened panel under the header, unless it is all in view already: on a phone it opens below the button, out
// of sight. The space of the header is the scroll-padding-top of the page (web/css/base.css).
function bringIntoView(panel, behavior) {
  const fixedTop = parseFloat(getComputedStyle(document.documentElement).scrollPaddingTop) || 0;
  if (isInView(panel.getBoundingClientRect(), fixedTop, window.innerHeight)) return;
  panel.scrollIntoView({ behavior, block: 'start' });
}

// "Guarda il trailer" opens the panel; "Riproduci" puts the player in it; "Chiudi" takes the player away (the video
// stops) and gives the focus back. A link to #trailer (the "Trailer" of the home) opens the panel.
function bindTrailer(root) {
  const toggle = root.querySelector('[data-trailer-toggle]');
  const panel = root.querySelector('[data-trailer]');
  if (!toggle || !panel) return;
  const src = trailerSrc(panel.dataset.trailer);
  if (!src) return;
  const start = panel.querySelector('[data-trailer-start]');
  const screen = panel.querySelector('.trailer-screen');
  toggle.hidden = false;

  const stop = () => {
    panel.querySelector('iframe')?.remove();
    start.hidden = false;
  };
  const setOpen = (open) => {
    panel.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
    if (!open) stop();
  };

  toggle.addEventListener('click', () => {
    const open = panel.hidden;
    setOpen(open);
    if (!open) return;
    panel.querySelector('[data-trailer-play]').focus({ preventScroll: true });
    bringIntoView(panel, scrollBehavior());
  });
  panel.querySelector('[data-trailer-play]').addEventListener('click', () => {
    const frame = document.createElement('iframe');
    frame.src = src;
    frame.title = panel.dataset.frameTitle;
    frame.allow = 'autoplay; encrypted-media; picture-in-picture; fullscreen';
    frame.allowFullscreen = true;
    frame.referrerPolicy = 'strict-origin-when-cross-origin';
    frame.className = 'trailer-player';
    start.hidden = true;
    screen.append(frame);
    frame.focus();
  });
  panel.querySelector('[data-trailer-close]').addEventListener('click', () => {
    setOpen(false);
    toggle.focus();
  });
  if (location.hash === '#trailer') {
    setOpen(true);
    panel.focus({ preventScroll: true });
    bringIntoView(panel, 'auto');
  }
}

/** The summary of the reminder: the showing chosen and the alarm chosen, as the server writes it. */
export function reminderSummary(showingText, alarmText, translate = t) {
  return translate('reminder.summary', { showing: showingText, alarm: alarmText });
}

// "Promemoria nel calendario" opens the panel and "Chiudi" closes it. Its choices are a form sent to the server, which
// makes the file or the address of Google Calendar; the script only rewrites the summary when a choice changes.
function bindReminder(root) {
  const toggle = root.querySelector('[data-reminder-toggle]');
  const panel = root.querySelector('#reminder');
  if (!toggle || !panel) return;
  toggle.hidden = false;
  const setOpen = (open) => {
    panel.hidden = !open;
    toggle.setAttribute('aria-expanded', String(open));
  };
  toggle.addEventListener('click', () => {
    const open = panel.hidden;
    setOpen(open);
    if (open) panel.focus();
  });
  panel.querySelector('[data-reminder-close]').addEventListener('click', () => {
    setOpen(false);
    toggle.focus();
  });
  const form = panel.querySelector('[data-reminder-form]');
  const summary = panel.querySelector('[data-reminder-summary]');
  if (!form || !summary) return;
  form.addEventListener('change', () => {
    const showing = form.querySelector('input[name="spettacolo"]:checked');
    const alarm = form.querySelector('input[name="avviso"]:checked');
    if (showing && alarm) summary.textContent = reminderSummary(showing.dataset.text, alarm.dataset.text);
  });
}

/** Starts the film page drawn by the server. `root` is its element (#view), which carries the day in data-date. */
export function enhanceFilm(root) {
  const date = root.dataset.date;
  bindPosterFit(root);
  bindReadMore(root);
  bindShare(root);
  bindTrailer(root);
  bindReminder(root);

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
