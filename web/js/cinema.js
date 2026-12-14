// The page of one cinema: its showtimes day by day. The server draws the list of cinemas (Pages/Cinemas.cshtml).
import { loadCatalog } from './data.js';
import { t, getLocale } from './i18n.js';
import { esc, ICONS, placeLine, webUrl } from './util.js';
import { cinemaColor, cinemaLogo } from './cinema-theme.js';
import { dayLabel, todayStr } from './dates.js';
import { filmUrl, cinemaUrl, cinemasUrl } from './urls.js';

function badge(cinema) {
  const logo = cinemaLogo(cinema.slug);
  return logo
    ? `<img class="cinema-logo lg" src="${esc(logo)}" alt="${esc(t('cinema.logoAlt', { name: cinema.name }))}" />`
    : `<span class="cinema-badge initial lg" aria-hidden="true">${esc((cinema.name || '?')[0])}</span>`;
}

export async function renderCinema(view, query, helpers) {
  return renderDetail(view, query.get('slug'), helpers, query.get('giorno'));
}

/** `day` (yyyy-MM-dd) opens the page on that day when the cinema has showings then, as the start times of the home ask. */
async function renderDetail(view, slug, { showLoading, showError }, day = null) {
  showLoading(view, t('state.loadingSchedule'));
  try {
    const catalog = await loadCatalog();
    const cinema = catalog.cinema(slug);
    if (!cinema) {
      view.innerHTML = `<div class="state"><p class="state-title">${esc(t('cinema.notFound'))}</p><a class="btn primary" href="${cinemasUrl()}">${esc(t('cinema.all'))}</a></div>`;
      return;
    }

    const showings = catalog.showingsOfCinema(slug);
    const dates = [...new Set(showings.map((s) => s.date))].sort();
    const today = todayStr();
    // Some cinemas are only listed: their showtimes are not collected, so the page sends to their own website.
    const elsewhere = !showings.length && !cinema.showingsUpdatedAt ? webUrl(cinema.website) : null;
    let selected = dates.includes(day) ? day : dates.includes(today) ? today : (dates.find((d) => d >= today) ?? dates[dates.length - 1]);

    view.innerHTML = `
      <a class="back-link" href="${cinemasUrl()}">${ICONS.chevL} ${esc(t('cinema.all'))}</a>
      <div class="cinema-head" style="--cinema-color:${cinemaColor(slug)}">
        ${badge(cinema)}
        <div>
          <h1>${esc(cinema.name)}</h1>
          <p class="state-sub">${esc(placeLine(cinema))}</p>
          <div class="hero-actions">
            <a class="btn ghost" target="_blank" rel="noopener" href="https://www.google.com/maps/search/?api=1&query=${cinema.latitude},${cinema.longitude}">${esc(t('cinema.maps'))}</a>
            ${cinema.website && !elsewhere ? `<a class="btn ghost" target="_blank" rel="noopener" href="${esc(cinema.website)}">${esc(t('cinema.website'))}</a>` : ''}
          </div>
        </div>
      </div>
      ${elsewhere ? `<div class="state">
        <p class="state-title">${esc(t('cinemas.showtimesOnSite'))}</p>
        <p class="state-sub">${esc(t('cinema.notCollected'))}</p>
        <a class="btn primary" target="_blank" rel="noopener" href="${esc(elsewhere)}">${esc(t('cinemas.goToSite'))}</a>
      </div>` : `<div class="datebar" id="cinemaDates" role="group" aria-label="${esc(t('date.list'))}">
        ${dates.map((d) => `<button type="button" class="pill" data-date="${d}"${d === selected ? ' aria-current="date"' : ''}>${esc(dayLabel(d))}</button>`).join('')}
      </div>
      <div id="cinemaFilms"></div>`}`;
    if (elsewhere) return;

    const box = view.querySelector('#cinemaFilms');
    const paintFilms = () => {
      const perFilm = new Map();
      for (const showing of showings.filter((s) => s.date === selected)) {
        if (!perFilm.has(showing.filmId)) perFilm.set(showing.filmId, []);
        perFilm.get(showing.filmId).push(showing);
      }
      const groups = [...perFilm.entries()]
        .map(([filmId, list]) => ({ film: catalog.film(filmId), list }))
        .sort((a, b) => a.film.title.localeCompare(b.film.title, getLocale()));
      box.innerHTML = groups.length ? groups.map(({ film, list }) => {
        // A start time may appear in several showings (different rooms): list it once, linked to its ticket page.
        const chips = [];
        for (const showing of list) {
          for (const time of showing.times) {
            if (!chips.some((c) => c.time === time && c.url === showing.sourceUrl)) chips.push({ time, url: showing.sourceUrl });
          }
        }
        chips.sort((a, b) => a.time.localeCompare(b.time));
        const buy = list.find((s) => s.sourceUrl)?.sourceUrl;
        return `<div class="result" id="film-${esc(film.slug)}">
          ${film.poster ? `<img class="result-poster" src="${esc(film.poster)}" alt="" data-initial="${esc(film.title[0])}" loading="lazy" />` : `<div class="result-poster ph">${esc(film.title[0])}</div>`}
          <div class="result-info">
            <a class="result-title" href="${esc(filmUrl(film))}">${esc(film.title)}</a>
            <div class="times-row">${chips.map(({ time, url }) => (url
    ? `<a class="time-chip" target="_blank" rel="noopener" href="${esc(url)}"><span class="time-text">${esc(time)}</span></a>`
    : `<span class="time-chip"><span class="time-text">${esc(time)}</span></span>`)).join('')}</div>
            ${buy ? `<a class="buy-link" target="_blank" rel="noopener" href="${esc(buy)}">${esc(t('film.buy'))} ${ICONS.arrowR}</a>` : ''}
          </div>
        </div>`;
      }).join('') : `<p class="empty-text">${esc(t('cinema.noShowingsOnDate'))}</p>`;
    };
    paintFilms();
    // A start time of the home leads here with #film-{slug}: the film exists only once the script has drawn it.
    if (location.hash.startsWith('#film-')) document.getElementById(decodeURIComponent(location.hash.slice(1)))?.scrollIntoView({ block: 'start' });
    view.querySelectorAll('#cinemaDates .pill').forEach((pill) => pill.addEventListener('click', () => {
      selected = pill.dataset.date;
      view.querySelectorAll('#cinemaDates .pill').forEach((p) => p.removeAttribute('aria-current'));
      pill.setAttribute('aria-current', 'date');
      paintFilms();
    }));
  } catch (e) {
    showError(view, e, () => renderDetail(view, slug, { showLoading, showError }, day));
  }
}
