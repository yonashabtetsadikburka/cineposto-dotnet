// Hash-router SPA: #/ #/films #/film?id= #/cerca #/mappa #/cinema. One index.html, no server-side routes.
// This module also runs what every page shares: the header (navigation, search, city, language, theme).
import { renderHome } from './home.js';
import { renderFilm } from './film.js';
import { renderCerca } from './cerca.js';
import { renderMappa } from './mappa.js';
import { renderCinema } from './cinema.js';
import { renderFilms } from './films.js';
import { loadCatalog } from './data.js';
import { searchFilms, searchCinemas, MIN_QUERY_LENGTH } from './search.js';
import { getCity, setCity, onCityChange } from './city.js';
import { t, getLanguage, getLocale, loadLanguage, pickLanguage, applyTranslations } from './i18n.js';
import { esc, ICONS } from './util.js';

const view = document.getElementById('view');
const LANGUAGE_KEY = 'cineposto-language';
const THEME_KEY = 'cineposto-theme';

// ---- Shared states (loading, error, empty). Text comes from the translations, never from here. ----
function showLoading(target, message = t('state.loading')) {
  target.innerHTML = `<div class="state"><div class="spinner" role="status" aria-label="${esc(t('state.loadingLabel'))}"></div><p>${esc(message)}</p></div>`;
}
function showError(target, error, retry) {
  const message = t(error?.key ?? 'error.unexpected');
  target.innerHTML = `<div class="state"><p class="state-title">${esc(t('error.title'))}</p><p class="state-sub">${esc(message)}</p>${retry ? `<button type="button" class="btn primary" data-retry>${esc(t('state.retry'))}</button>` : ''}</div>`;
  target.querySelector('[data-retry]')?.addEventListener('click', retry);
}
function showEmpty(target) {
  target.innerHTML = `<div class="state"><p class="state-title">${esc(t('state.emptyTitle'))}</p><p class="state-sub">${esc(t('state.emptySubtitle'))}</p></div>`;
}
function showNoData(target, retry) {
  target.innerHTML = `<div class="state"><p class="state-title">${esc(t('state.noData'))}</p>${retry ? `<button type="button" class="btn primary" data-retry>${esc(t('state.retry'))}</button>` : ''}</div>`;
  target.querySelector('[data-retry]')?.addEventListener('click', retry);
}
const helpers = { showLoading, showError, showEmpty, showNoData };

function setActive(route) {
  for (const link of document.querySelectorAll('[data-route]')) {
    if (link.dataset.route === route) link.setAttribute('aria-current', 'page');
    else link.removeAttribute('aria-current');
  }
}

// ---- Router ----
let lastHash = '#/';

const currentPath = () => (location.hash || '#/').slice(1).split('?')[0] || '/';

async function route() {
  view._cleanup?.();
  view._cleanup = null;
  const raw = (location.hash || '#/').slice(1);
  const [path, qs] = raw.split('?');
  const query = new URLSearchParams(qs || '');
  if (path === '/film') {
    // Remember where the user came from, for the back button of the film page.
    try {
      const previous = lastHash.slice(1).split('?')[0];
      sessionStorage.setItem('cineposto-back', (previous && previous !== '/film') ? lastHash : '#/');
    } catch { /* storage is optional */ }
  }
  // A new page starts from the top, also while its data is loading.
  window.scrollTo({ top: 0 });
  try {
    if (path === '/films') { setActive('films'); await renderFilms(view, helpers); }
    else if (path === '/film') { setActive(null); await renderFilm(view, query, helpers); }
    else if (path === '/cerca') { setActive(null); await renderCerca(view, query, helpers); }
    else if (path === '/mappa') { setActive('mappa'); await renderMappa(view, helpers); }
    else if (path === '/cinema') { setActive('cinema'); await renderCinema(view, query, helpers); }
    else {
      // Any other address shows the home, also those of the footer pages, which are still to be written.
      setActive(currentPath() === '/' ? 'home' : null);
      await renderHome(view, helpers);
    }
  } catch (e) {
    showError(view, e, route);
  }
  lastHash = location.hash || '#/';
  view.querySelector('[data-autoscroll]')?.scrollIntoView({ block: 'start' });
  if (citySelect.options.length < 2) paintCities();
}

// ---- Header layout ----
// The header has a different row order at each width. The elements are moved to match it, so that the keyboard
// follows what the eye sees.
const header = document.getElementById('siteHeader');
const HEADER_ORDER = {
  mobile: ['brand', 'controls', 'search', 'nav'],
  tablet: ['brand', 'nav', 'controls', 'search'],
  desktop: ['brand', 'nav', 'search', 'controls'],
};
const fromTablet = matchMedia('(min-width: 640px)');
const fromDesktop = matchMedia('(min-width: 1024px)');

function arrangeHeader() {
  const order = HEADER_ORDER[fromDesktop.matches ? 'desktop' : fromTablet.matches ? 'tablet' : 'mobile'];
  const parts = order.map((name) => header.querySelector(`[data-part="${name}"]`));
  if (parts.every((part, i) => header.children[i] === part)) return;
  const focused = header.contains(document.activeElement) ? document.activeElement : null;
  header.append(...parts);
  focused?.focus({ preventScroll: true });
}
fromTablet.addEventListener('change', arrangeHeader);
fromDesktop.addEventListener('change', arrangeHeader);
arrangeHeader();

// The day bar of the home sticks right below the header, whatever its height: no fixed offset.
new ResizeObserver(() => {
  document.documentElement.style.setProperty('--header-height', `${header.getBoundingClientRect().height}px`);
}).observe(header);

// ---- Theme (dark unless the user chose light; the choice is saved in localStorage) ----
const themeButton = document.getElementById('themeToggle');
const currentTheme = () => (document.documentElement.dataset.theme === 'light' ? 'light' : 'dark');
function paintTheme() {
  const light = currentTheme() === 'light';
  // The icon and the name say what the button does.
  themeButton.innerHTML = light ? ICONS.moon : ICONS.sun;
  themeButton.setAttribute('aria-label', t(light ? 'topbar.themeToDark' : 'topbar.themeToLight'));
  // The browser UI (mobile address bar) takes the color of the page.
  const pageColor = getComputedStyle(document.documentElement).getPropertyValue('--bg').trim();
  if (pageColor) document.querySelector('meta[name="theme-color"]').setAttribute('content', pageColor);
}
themeButton.addEventListener('click', () => {
  const next = currentTheme() === 'light' ? 'dark' : 'light';
  document.documentElement.dataset.theme = next;
  try { localStorage.setItem(THEME_KEY, next); } catch { /* storage is optional */ }
  paintTheme();
});

// ---- City ----
const citySelect = document.getElementById('citySelect');
const cityName = document.getElementById('cityName');

function paintCity() {
  citySelect.value = getCity();
  cityName.textContent = getCity() || t('topbar.allRegion');
}
async function paintCities() {
  let cities = [];
  try {
    cities = [...(await loadCatalog()).cities].sort((a, b) => a.localeCompare(b, getLocale()));
  } catch {
    // The page shows the error. Only the whole region can be chosen until the data arrives.
  }
  citySelect.innerHTML = `<option value="">${esc(t('topbar.allRegion'))}</option>`
    + cities.map((city) => `<option value="${esc(city)}">${esc(city)}</option>`).join('');
  paintCity();
}
citySelect.addEventListener('change', () => {
  setCity(citySelect.value);
  // The city filters the home: from another page the choice leads there.
  if (currentPath() !== '/') location.hash = '#/';
});
onCityChange(paintCity);

// ---- Language (Italian is the default; the choice is saved in localStorage) ----
async function fetchMessages(language) {
  const response = await fetch(`i18n/${language}.json`);
  if (!response.ok) throw new Error(`Cannot load i18n/${language}.json (${response.status})`);
  return response.json();
}
function storedLanguage() {
  try { return localStorage.getItem(LANGUAGE_KEY); } catch { return null; }
}
async function switchLanguage(language) {
  await loadLanguage(language, fetchMessages);
  try { localStorage.setItem(LANGUAGE_KEY, language); } catch { /* storage is optional */ }
  applyTranslations();
  paintTheme();
  await paintCities();
}
document.getElementById('langToggle').addEventListener('click', async () => {
  await switchLanguage(getLanguage() === 'it' ? 'en' : 'it');
  closeLive();
  liveBox.innerHTML = '';
  await route();
});

// ---- Search box in the header: films and cinemas ----
const liveInput = document.getElementById('liveQ');
const liveBox = document.getElementById('liveResults');
const searchArea = liveInput.closest('.tb-search');
let liveTimer = null;
let liveItems = [];
let liveIndex = -1;

function closeLive() {
  clearTimeout(liveTimer);
  liveBox.hidden = true;
  liveInput.setAttribute('aria-expanded', 'false');
  liveInput.removeAttribute('aria-activedescendant');
  liveIndex = -1;
}
function paintLiveActive() {
  liveBox.querySelectorAll('.live-item').forEach((el, i) => {
    el.classList.toggle('active', i === liveIndex);
    el.setAttribute('aria-selected', String(i === liveIndex));
    if (i === liveIndex) {
      liveInput.setAttribute('aria-activedescendant', el.id);
      el.scrollIntoView({ block: 'nearest' });
    }
  });
}
function liveItemHtml(item, i) {
  const image = item.cinema
    ? '<span class="live-ph" aria-hidden="true">' + esc(item.title[0]) + '</span>'
    : item.image
      ? `<img src="${esc(item.image)}" alt="" data-initial="${esc(item.title[0])}" loading="lazy" />`
      : `<span class="live-ph" aria-hidden="true">${esc(item.title[0])}</span>`;
  // The options are reached with the arrow keys from the input, not with Tab.
  return `<a class="live-item" id="live-option-${i}" role="option" aria-selected="false" tabindex="-1" href="${item.href}">${image}<span><strong>${esc(item.title)}</strong><br /><small>${esc(item.detail)}</small></span></a>`;
}
async function runLive() {
  const text = liveInput.value.trim();
  if (text.length < MIN_QUERY_LENGTH) { closeLive(); liveBox.innerHTML = ''; return; }
  liveIndex = -1;
  liveInput.removeAttribute('aria-activedescendant');
  try {
    const catalog = await loadCatalog();
    liveItems = [
      ...searchFilms(catalog.films, text, getLocale(), 6).map((f) => ({
        href: `#/film?id=${f.id}`,
        title: f.title,
        image: f.poster,
        detail: f.durationMinutes ? t('film.minutes', { n: f.durationMinutes }) : '',
      })),
      ...searchCinemas(catalog.cinemas, text, getLocale(), 3).map((c) => ({
        href: `#/cinema?slug=${encodeURIComponent(c.slug)}`,
        title: c.name,
        cinema: true,
        detail: c.city,
      })),
    ];
    liveBox.innerHTML = liveItems.length
      ? liveItems.map(liveItemHtml).join('')
      : `<p class="live-empty">${esc(t('search.noResults'))}</p>`;
  } catch (e) {
    liveItems = [];
    liveBox.innerHTML = `<p class="live-empty">${esc(t(e?.key ?? 'error.unexpected'))}</p>`;
  }
  liveBox.hidden = false;
  liveInput.setAttribute('aria-expanded', 'true');
}
liveInput.addEventListener('input', () => {
  clearTimeout(liveTimer);
  liveTimer = setTimeout(runLive, 250);
});
liveInput.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { closeLive(); }
  else if (e.key === 'Enter') {
    e.preventDefault();
    if (liveIndex >= 0 && liveItems[liveIndex]) location.hash = liveItems[liveIndex].href;
    else if (liveInput.value.trim().length >= MIN_QUERY_LENGTH) location.hash = `#/cerca?q=${encodeURIComponent(liveInput.value.trim())}`;
    closeLive();
  } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
    if (liveBox.hidden || !liveItems.length) return;
    e.preventDefault();
    const step = e.key === 'ArrowDown' ? 1 : -1;
    liveIndex = liveIndex < 0 && step < 0 ? liveItems.length - 1 : (liveIndex + step + liveItems.length) % liveItems.length;
    paintLiveActive();
  }
});
searchArea.addEventListener('focusout', (e) => {
  if (!searchArea.contains(e.relatedTarget)) closeLive();
});
liveBox.addEventListener('mousedown', (e) => e.preventDefault()); // keeps the focus until the click lands
liveBox.addEventListener('click', () => closeLive());

// ---- Images ----
// Posters and backdrops come from the data source, so an address can be broken. A failed poster is replaced by
// the placeholder with the initial of the title, and a failed background is simply removed.
document.addEventListener('error', (event) => {
  const img = event.target;
  if (!(img instanceof HTMLImageElement)) return;
  const initial = img.dataset.initial || '?';
  const replaceWith = (className) => {
    const placeholder = document.createElement('span');
    placeholder.className = className;
    placeholder.setAttribute('aria-hidden', 'true');
    placeholder.textContent = initial;
    img.replaceWith(placeholder);
  };
  if (img.classList.contains('poster-art')) replaceWith('poster-art placeholder');
  else if (img.classList.contains('result-poster')) replaceWith('result-poster ph');
  else if (img.closest('.live-item')) replaceWith('live-ph');
  else if (img.matches('.hero-art, .hero-poster, .hero-bg, .hero-fg')) img.remove();
}, true);

// ---- Start ----
async function start() {
  try {
    await loadLanguage(pickLanguage(storedLanguage()), fetchMessages);
  } catch {
    // Without translations the keys are shown as they are, which is visible and still usable.
  }
  applyTranslations();
  paintTheme();
  paintCities();
  window.addEventListener('hashchange', route);
  // replaceState does not fire hashchange, so the first page is not rendered twice.
  if (!location.hash) history.replaceState(null, '', '#/');
  await route();
}
start();
