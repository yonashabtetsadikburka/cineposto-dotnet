// The film card of the Films page: the whole card is one link. It uses the same poster frame as the home.
import { t } from './i18n.js';
import { esc } from './util.js';
import { filmUrl } from './urls.js';

/** The poster in its 2:3 frame, or the initial of the title when there is none. Posters are decorative. */
export function posterHtml(film) {
  const initial = esc((film.title || '?')[0]);
  return film.poster
    ? `<img class="poster-art" data-poster src="${esc(film.poster)}" alt="" data-initial="${initial}" loading="lazy" />`
    : `<span class="poster-art placeholder" aria-hidden="true">${initial}</span>`;
}

/** `extra` is extra HTML, already escaped, shown under the card. */
export function filmCard(film, { extra = '' } = {}) {
  const meta = film.durationMinutes ? `<span class="film-meta">${esc(t('film.minutes', { n: film.durationMinutes }))}</span>` : '';
  return `<a class="card" href="${esc(filmUrl(film))}"><span class="poster-frame">${posterHtml(film)}</span>`
    + `<span class="card-title">${esc(film.title)}</span>${meta}${extra}</a>`;
}
