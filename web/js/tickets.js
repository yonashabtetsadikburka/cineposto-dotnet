// The showtime ticket: a link in one of three states (next, later, past). Color is never the only cue: the
// accessible name says the state, and the legend of the home explains the three looks.
import { t } from './i18n.js';
import { esc } from './util.js';

/** The accessible name, such as "15:10, prossimo spettacolo". */
export function ticketLabel({ time, state, vo }) {
  const parts = [time];
  if (state === 'next') parts.push(t('ticket.next'));
  if (state === 'past') parts.push(t('ticket.past'));
  if (vo) parts.push(t('ticket.vo'));
  return parts.join(', ');
}

/**
 * `external` opens the page of the cinema in a new tab. `key` identifies the ticket across repaints.
 * `markVo` writes VO on an original language ticket, for places where not every time is in that language.
 */
export function ticketHtml(ticket, { href, external = false, key = '', markVo = false }) {
  const target = external ? ' target="_blank" rel="noopener"' : '';
  const mark = markVo && ticket.vo ? `<span class="ticket-vo" aria-hidden="true">${esc(t('home.voShort'))}</span>` : '';
  return `<a class="ticket is-${ticket.state}" href="${esc(href)}"${target} aria-label="${esc(ticketLabel(ticket))}" data-key="${esc(key)}">${esc(ticket.time)}${mark}</a>`;
}

/** The "+N" ticket that stands for the start times that do not fit in a card. */
export function moreTicketHtml(count, { href, key = '' }) {
  return `<a class="ticket is-more" href="${esc(href)}" aria-label="${esc(t('ticket.more', { count }))}" data-key="${esc(key)}">+${count}</a>`;
}
