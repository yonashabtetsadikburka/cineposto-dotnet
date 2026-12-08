// Home: featured film, day bar, the films of the day and the programme of each cinema.
// The rules are in home-model.js. This module draws them and keeps the focus where it is.
import { loadCatalog } from './data.js';
import { t, getLocale } from './i18n.js';
import { esc, ICONS } from './util.js';
import {
  weekDates, dayParts, longDate, dayMonth, fullDate, pickDefaultDate, romeNow, getSelectedDate, setSelectedDate,
} from './dates.js';
import { dayProgramme, gridCards, cinemaBlocks, featuredFilms, heroModel } from './home-model.js';
import { ticketHtml, moreTicketHtml } from './tickets.js';
import { posterHtml } from './film-card.js';
import { bindPosterFit } from './poster.js';
import { getCity, setCity, onCityChange } from './city.js';

const CLOCK_CHECK_MS = 15 * 1000;

const filmUrl = (film) => `#/film?id=${film.id}`;
const showtimesUrl = (film) => `#/film?id=${film.id}&orari=1`;
const trailerUrl = (film) => `https://www.youtube.com/results?search_query=${encodeURIComponent(`${film.title} trailer`)}`;

// What each region was last drawn with.
const drawn = new WeakMap();

/** Replaces the content of a region only when it changes, so images and focus are not disturbed for nothing. */
function setHtml(region, html) {
  if (drawn.get(region) === html) return false;
  drawn.set(region, html);
  region.innerHTML = html;
  return true;
}

/** Runs a repaint and gives the focus back to the same control, found by its key. */
function keepFocus(root, repaint) {
  const active = document.activeElement;
  const key = root.contains(active) ? active.dataset?.key : null;
  repaint();
  if (key && !active.isConnected) root.querySelector(`[data-key="${CSS.escape(key)}"]`)?.focus({ preventScroll: true });
}

// ---- Hero ----
function heroMeta(film, cinemaCount) {
  return [
    film.genres[0],
    film.durationMinutes ? t('home.heroMinutes', { count: film.durationMinutes }) : '',
    t('home.inCinemas', { count: cinemaCount }),
  ].filter(Boolean).join(', ');
}

function leadText(lead) {
  if (lead.kind === 'none') return t('home.leadNone');
  if (lead.kind === 'firstAt') return t('home.leadFirstAt', { time: lead.time, cinema: lead.cinema });
  if (lead.kind === 'nextAt') return t('home.leadNextAt', { time: lead.time, cinema: lead.cinema });
  return lead.minutes === 0
    ? t('home.leadNow', { cinema: lead.cinema })
    : t('home.leadCountdown', { count: lead.minutes, cinema: lead.cinema });
}

function heroMedia(film) {
  if (film.backdrop) return `<div class="hero-media"><img class="hero-art" src="${esc(film.backdrop)}" alt="" /></div>`;
  if (!film.poster) return '';
  // No wide image: the poster, blurred, is the background. Where the image is not behind the text, the poster
  // itself is shown on top of it.
  return `<div class="hero-media"><img class="hero-art is-blurred" src="${esc(film.poster)}" alt="" />`
    + `<img class="hero-poster" src="${esc(film.poster)}" alt="" /></div>`;
}

function heroHtml(entry, model, index, total) {
  const { film } = entry;
  const dots = total > 1
    ? `<div class="hero-dots" role="group" aria-label="${esc(t('home.featured'))}">${Array.from({ length: total }, (_, i) => (
      `<button type="button" class="hero-dot" data-slide="${i}" data-key="slide-${i}" aria-label="${esc(t('home.slide', { n: i + 1, total }))}"${i === index ? ' aria-current="true"' : ''}></button>`
    )).join('')}</div>`
    : '';
  const rows = model.rows.map((row) => `
    <li class="hero-row">
      <span class="hero-cinema">${esc(row.cinema.name)}</span>
      <span class="tickets">${row.tickets.map((ticket) => ticketHtml(ticket, {
    href: ticket.url ?? showtimesUrl(film),
    external: Boolean(ticket.url),
    key: `hero-${row.cinema.slug}-${ticket.time}`,
    markVo: true,
  })).join('')}</span>
    </li>`).join('');

  return `
  <section class="container hero" aria-label="${esc(t('home.featured'))}">
    <div class="hero-card">
      ${dots}
      ${heroMedia(film)}
      <div class="hero-content">
        <p class="hero-meta">${esc(heroMeta(film, model.cinemaCount))}</p>
        <h1 class="hero-title">${esc(film.title)}</h1>
        ${film.description ? `<p class="hero-description">${esc(film.description)}</p>` : ''}
        <p class="hero-lead" data-lead></p>
        <ul class="hero-rows">${rows}</ul>
        <div class="hero-actions">
          <a class="cta cta-primary" data-key="hero-times" href="${showtimesUrl(film)}">${esc(t('home.allTimes'))}</a>
          <a class="cta cta-ghost" data-key="hero-trailer" target="_blank" rel="noopener" href="${esc(trailerUrl(film))}">${ICONS.playSolid}${esc(t('home.trailer'))}</a>
          <a class="text-link" data-key="hero-details" href="${filmUrl(film)}">${esc(t('home.details'))}</a>
        </div>
      </div>
    </div>
  </section>`;
}

// ---- Film grid ----
function cardHtml(card) {
  const { film } = card;
  const meta = [
    film.durationMinutes ? t('film.minutes', { n: film.durationMinutes }) : '',
    t('home.inCinemas', { count: card.cinemaCount }),
  ].filter(Boolean).join(', ');
  const tickets = card.tickets.map((ticket) => ticketHtml(ticket, {
    href: showtimesUrl(film), key: `film-${film.id}-${ticket.time}`, markVo: !card.allVo,
  })).join('');
  const more = card.more ? moreTicketHtml(card.more, { href: showtimesUrl(film), key: `film-${film.id}-more` }) : '';
  return `
  <article class="film">
    <div class="film-art">
      <a class="poster-frame" href="${filmUrl(film)}" tabindex="-1" aria-hidden="true">${posterHtml(film)}</a>
      ${card.allVo ? `<span class="vo-chip">${esc(t('home.vo'))}</span>` : ''}
    </div>
    <div>
      <h3 class="film-title"><a data-key="film-${film.id}" href="${filmUrl(film)}">${esc(film.title)}</a></h3>
      <p class="film-meta">${esc(meta)}</p>
    </div>
    ${card.finished
    ? `<p class="film-done">${esc(t('home.noMoreToday'))}</p>`
    : `<div class="tickets">${tickets}${more}</div>`}
  </article>`;
}

// ---- Programme by cinema ----
function screeningHtml(cinema, entry) {
  const { film } = entry;
  const meta = [
    film.durationMinutes ? t('film.minutes', { n: film.durationMinutes }) : '',
    entry.allVo ? t('home.voLower') : '',
  ].filter(Boolean).join(', ');
  return `
  <li class="screening">
    <span class="thumb poster-frame">${posterHtml(film)}</span>
    <div class="screening-info">
      <a class="screening-title" data-key="row-${esc(cinema.slug)}-${film.id}" href="${filmUrl(film)}">${esc(film.title)}</a>
      ${meta ? `<p class="film-meta">${esc(meta)}</p>` : ''}
    </div>
    <div class="tickets">${entry.tickets.map((ticket) => ticketHtml(ticket, {
    href: ticket.url ?? showtimesUrl(film),
    external: Boolean(ticket.url),
    key: `row-${cinema.slug}-${film.id}-${ticket.time}`,
    markVo: !entry.allVo,
  })).join('')}</div>
  </li>`;
}

function blockHtml(block, date) {
  const { cinema } = block;
  const heading = `cinema-${esc(cinema.slug)}`;
  const next = block.nextDate
    ? `<button type="button" class="text-link" data-goto="${block.nextDate}" data-key="goto-${esc(cinema.slug)}">${esc(t('home.seeDate', { date: dayMonth(block.nextDate) }))}</button>`
    : `<span>${esc(t('home.nothingScheduled'))}</span>`;
  return `
  <article class="cinema-block" aria-labelledby="${heading}">
    <div class="cinema-block-head">
      <div class="cinema-block-name">
        <h3 id="${heading}">${esc(cinema.name)}</h3>
        <span>${esc(cinema.city)}</span>
      </div>
      <a class="text-link" data-key="cinema-${esc(cinema.slug)}" href="#/cinema?slug=${encodeURIComponent(cinema.slug)}">${esc(t('home.cinemaPage'))}<span class="sr-only">: ${esc(cinema.name)}</span></a>
    </div>
    ${block.films.length
    ? `<ul class="screenings">${block.films.map((entry) => screeningHtml(cinema, entry)).join('')}</ul>`
    : `<p class="cinema-block-empty">${esc(t('home.noShowings', { date: dayMonth(date) }))} ${next}</p>`}
  </article>`;
}

export async function renderHome(view, { showLoading, showError, showNoData }) {
  const state = { date: null, slide: 0, staleDismissed: false };
  let catalog = null;
  let regions = null;
  let clock = null;
  let stamp = '';
  let today = '';
  let alive = true;
  let dayBarObserver = null;

  const stopCity = onCityChange(() => {
    if (!regions) return;
    state.slide = 0;
    paintChips();
    paintDay({ announce: true });
  });

  view._cleanup = () => {
    alive = false;
    clearInterval(clock);
    document.removeEventListener('visibilitychange', tick);
    dayBarObserver?.disconnect();
    document.documentElement.style.removeProperty('--daybar-height');
    stopCity();
  };

  async function load({ force = false } = {}) {
    showLoading(view, t('state.loadingSchedule'));
    regions = null;
    try {
      catalog = await loadCatalog({ force });
    } catch (e) {
      if (alive) showError(view, e, () => load({ force: true }));
      return;
    }
    if (!alive) return;
    if (!catalog.dates.length) {
      showNoData(view, () => load({ force: true }));
      return;
    }
    const now = romeNow();
    today = now.date;
    stamp = `${now.date} ${now.minutes}`;
    if (!state.date) {
      // The day chosen before (shared with the Films page), else today if it has showings, else the closest
      // day that has some.
      state.date = getSelectedDate() ?? pickDefaultDate(catalog.dates, today);
      setSelectedDate(state.date);
    }
    build();
  }

  // The parts that never change with the day or the city. Their controls are updated in place.
  function build() {
    view.innerHTML = `
    <div class="home">
      <div class="container" data-region="notice"></div>
      <div data-region="hero"></div>
      <div class="day-bar">
        <div class="container"><div class="day-scroll" role="group" aria-label="${esc(t('home.chooseDay'))}" data-region="days"></div></div>
      </div>
      <section class="container section-films" aria-labelledby="filmsTitle">
        <div class="section-title">
          <h2 id="filmsTitle"></h2>
          <a class="text-link" href="#/films">${esc(t('home.allFilms'))}</a>
        </div>
        <p class="legend">${esc(t('home.legend'))}</p>
        <div data-region="grid"></div>
      </section>
      <section class="container section-cinemas" aria-labelledby="cinemasTitle">
        <h2 id="cinemasTitle">${esc(t('home.byCinema'))}</h2>
        <div class="chips" role="group" aria-label="${esc(t('home.filterByCity'))}" data-region="chips"></div>
        <div class="cinema-blocks" data-region="blocks"></div>
      </section>
      <p class="sr-only" role="status" data-region="announce"></p>
    </div>`;
    regions = Object.fromEntries([...view.querySelectorAll('[data-region]')].map((el) => [el.dataset.region, el]));
    regions.title = view.querySelector('#filmsTitle');

    buildDays();
    buildChips();
    paintDay();

    const dayBar = view.querySelector('.day-bar');
    dayBarObserver?.disconnect();
    dayBarObserver = new ResizeObserver(() => {
      document.documentElement.style.setProperty('--daybar-height', `${dayBar.offsetHeight}px`);
      revealDay();
    });
    dayBarObserver.observe(dayBar);
  }

  // ---- Day bar ----
  function buildDays() {
    const week = weekDates();
    // A day outside the week is shown only when the data is out of date.
    const days = week.includes(state.date) ? week : [state.date, ...week];
    regions.days.innerHTML = days.map((date) => {
      const parts = dayParts(date);
      const isToday = date === today;
      const name = isToday ? t('home.todayLong', { date: longDate(date) }) : longDate(date);
      return `<button type="button" class="day" data-date="${date}" aria-label="${esc(name)}">`
        + `<span class="day-name">${esc(isToday ? t('date.today') : parts.weekday)}</span>`
        + `<span class="day-number">${parts.day}</span></button>`;
    }).join('');
    for (const button of regions.days.children) {
      button.addEventListener('click', () => chooseDate(button.dataset.date));
    }
  }

  // Scrolls the day bar, never the page, until the chosen day is in view.
  function revealDay() {
    const scroller = regions?.days;
    const button = scroller?.querySelector('[aria-current]');
    if (!button) return;
    const frame = scroller.getBoundingClientRect();
    const box = button.getBoundingClientRect();
    const margin = 8;
    if (box.left < frame.left + margin) scroller.scrollLeft -= frame.left + margin - box.left;
    else if (box.right > frame.right - margin) scroller.scrollLeft += box.right - frame.right + margin;
  }

  function chooseDate(date) {
    state.date = date;
    state.slide = 0;
    setSelectedDate(date);
    // A "see this day" button may point to a day that is not in the bar yet.
    if (!regions.days.querySelector(`[data-date="${date}"]`)) buildDays();
    paintDay({ announce: true });
  }

  // ---- City chips ----
  function buildChips() {
    const cities = [...catalog.cities].sort((a, b) => a.localeCompare(b, getLocale()));
    regions.chips.innerHTML = ['', ...cities]
      .map((city) => `<button type="button" class="chip" data-city="${esc(city)}">${esc(city || t('home.allCities'))}</button>`)
      .join('');
    for (const chip of regions.chips.children) chip.addEventListener('click', () => setCity(chip.dataset.city));
    paintChips();
  }

  function paintChips() {
    for (const chip of regions.chips.children) chip.setAttribute('aria-pressed', String(chip.dataset.city === getCity()));
  }

  // ---- What depends on the day, the city and the time ----
  function dayName() {
    return state.date === today ? t('home.todayInline', { date: longDate(state.date) }) : longDate(state.date);
  }

  function paintDay({ announce = false } = {}) {
    for (const button of regions.days.children) {
      if (button.dataset.date === state.date) button.setAttribute('aria-current', 'date');
      else button.removeAttribute('aria-current');
    }
    revealDay();
    paintNotice();
    regions.title.textContent = t('home.inTheaters', { day: dayName() });
    const count = paintContent();
    if (announce) regions.announce.textContent = t('home.announce', { day: dayName(), count });
  }

  function paintNotice() {
    // A day in the past can only be shown when the data is out of date.
    const stale = state.date < today && !state.staleDismissed;
    const changed = setHtml(regions.notice, stale
      ? `<div class="stale-banner" role="status">${ICONS.warn}<span>${esc(t('date.stale', { date: fullDate(state.date) }))}</span><button type="button" aria-label="${esc(t('date.staleClose'))}">${ICONS.x}</button></div>`
      : '');
    if (changed && stale) {
      regions.notice.querySelector('button').addEventListener('click', () => {
        state.staleDismissed = true;
        paintNotice();
      });
    }
  }

  function paintContent() {
    const now = romeNow();
    const locale = getLocale();
    const programme = dayProgramme(catalog, state.date, getCity());
    paintHero(featuredFilms(programme, state.date, now, locale), now);

    const cards = gridCards(programme, state.date, now, locale);
    const nextDate = catalog.dates.find((date) => date > state.date && dayProgramme(catalog, date, getCity()).length);
    setHtml(regions.grid, cards.length
      ? `<div class="film-grid">${cards.map(cardHtml).join('')}</div>`
      : `<p class="empty-text">${esc(t('home.noShowings', { date: dayMonth(state.date) }))} ${nextDate
        ? `<button type="button" class="text-link" data-goto="${nextDate}" data-key="goto-grid">${esc(t('home.seeDate', { date: dayMonth(nextDate) }))}</button>`
        : esc(t('home.nothingScheduled'))}</p>`);

    setHtml(regions.blocks, cinemaBlocks(catalog, programme, state.date, now, getCity(), locale)
      .map((block) => blockHtml(block, state.date)).join(''));

    for (const button of view.querySelectorAll('[data-goto]')) button.onclick = () => chooseDate(button.dataset.goto);
    bindPosterFit(view);
    return cards.length;
  }

  function paintHero(featured, now) {
    if (!featured.length) {
      // The page keeps its main heading when there is no film to feature.
      setHtml(regions.hero, `<h1 class="sr-only">${esc(t('app.title'))}</h1>`);
      return;
    }
    state.slide = Math.min(state.slide, featured.length - 1);
    const entry = featured[state.slide];
    const model = heroModel(entry, state.date, now, getLocale());
    if (setHtml(regions.hero, heroHtml(entry, model, state.slide, featured.length))) {
      for (const dot of regions.hero.querySelectorAll('[data-slide]')) {
        dot.addEventListener('click', () => {
          state.slide = Number(dot.dataset.slide);
          keepFocus(regions.hero, () => paintHero(featured, romeNow()));
          bindPosterFit(view);
        });
      }
    }
    // Written apart from the rest: the countdown changes every minute and must not redraw the images.
    const lead = regions.hero.querySelector('[data-lead]');
    lead.textContent = leadText(model.lead);
    lead.classList.toggle('is-countdown', model.lead.kind === 'countdown');
  }

  // Start times go from "later" to "past" while the page stays open.
  function tick() {
    if (!regions || document.hidden) return;
    const now = romeNow();
    const next = `${now.date} ${now.minutes}`;
    if (next === stamp) return;
    stamp = next;
    if (now.date !== today) {
      today = now.date;
      buildDays();
    }
    keepFocus(view, () => paintDay());
  }

  clock = setInterval(tick, CLOCK_CHECK_MS);
  document.addEventListener('visibilitychange', tick);
  await load();
}
