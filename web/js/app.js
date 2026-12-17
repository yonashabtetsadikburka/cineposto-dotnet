// Runs on every page. The server draws the whole page at its own address (src/CinePosto.Web/Pages) and says in
// <body data-page> which page it is; this module adds what needs a script there, and runs what every page shares:
// the header (search, menu, city, theme) and broken images.
// The language is the one of <html lang>: changing it is a form sent to the server, which draws the page again.
import { enhanceHome, enhanceSchedule } from './home.js';
import { enhanceFilm } from './film.js';
import { enhanceMap } from './mappa.js';
import { bindPosterFit, replaceWithPlaceholder } from './poster.js';
import { t, loadLanguage, pickLanguage } from './i18n.js';
import { registerServiceWorker, reloadWhenOnline, themeOfCookies } from './pwa.js';
import { esc } from './util.js';

const view = document.getElementById('view');
const header = document.getElementById('siteHeader');
const THEME_COOKIE = 'cp_theme';
const ONE_YEAR_SECONDS = 365 * 24 * 60 * 60;
const MIN_QUERY_LENGTH = 2;
const searchUrl = (query) => `/cerca?q=${encodeURIComponent(query)}`;

/** The forms of the filters are sent as soon as a choice changes; their button stays for those without scripts. */
function bindAutoSubmit(root) {
  for (const form of root.querySelectorAll('form[data-auto-submit]')) {
    form.querySelector('[data-apply]')?.setAttribute('hidden', '');
    form.addEventListener('change', () => form.requestSubmit());
    // A menu left on "all" says nothing: it stays out of the address.
    form.addEventListener('formdata', (e) => {
      for (const [name, value] of [...e.formData.entries()]) if (value === '') e.formData.delete(name);
    });
  }
}

// ---- The content of the page ----
/** On phones the days do not all fit: brings the chosen one into view, moving only its own strip and not the page. */
function showChosenDay() {
  const day = view.querySelector('.day-scroll .day[aria-current]');
  const strip = day?.closest('.day-scroll');
  if (!strip) return;
  const dayBox = day.getBoundingClientRect();
  const stripBox = strip.getBoundingClientRect();
  if (dayBox.left >= stripBox.left && dayBox.right <= stripBox.right) return;
  strip.scrollLeft += dayBox.left + dayBox.width / 2 - (stripBox.left + stripBox.width / 2);
}

async function renderPage() {
  if (!view) return; // the error pages have no content to draw
  const pages = {
    home: () => enhanceHome(view),
    films: () => { bindAutoSubmit(view); bindPosterFit(view); },
    film: () => enhanceFilm(view),
    cinema: () => enhanceSchedule(view),
    map: () => enhanceMap(view),
  };
  const render = pages[document.body.dataset.page];
  if (!render) return;
  try {
    await render();
  } catch (e) {
    // The page drawn by the server stays as it is: only what the script adds is missing.
    console.error(e);
  }
  showChosenDay();
}

// ---- Header: the search field and the menu of phones ----
// Below 720px the search field and the menu open under the header row. Only one is open at a time.
const searchToggle = document.getElementById('searchToggle');
const menuToggle = document.getElementById('menuToggle');
const menuPanel = document.getElementById('siteMenu');
const phone = matchMedia('(max-width: 719.98px)');

function setSearchOpen(open, { focus = false } = {}) {
  header.classList.toggle('is-search-open', open);
  searchToggle.setAttribute('aria-expanded', String(open));
  if (open) {
    setMenuOpen(false);
    if (focus) liveInput.focus();
  }
}
function setMenuOpen(open) {
  menuPanel.hidden = !open;
  header.classList.toggle('is-menu-open', open);
  menuToggle.setAttribute('aria-expanded', String(open));
  if (open) setSearchOpen(false);
}
searchToggle.addEventListener('click', () => setSearchOpen(!header.classList.contains('is-search-open'), { focus: true }));
menuToggle.addEventListener('click', () => setMenuOpen(menuPanel.hidden));
header.addEventListener('keydown', (e) => {
  if (e.key !== 'Escape' || !phone.matches) return;
  if (!menuPanel.hidden) { setMenuOpen(false); menuToggle.focus(); }
  else if (header.classList.contains('is-search-open') && liveBox.hidden) { setSearchOpen(false); searchToggle.focus(); }
});
// From a phone to a wider screen both open under the header row: they are closed so the row is the same as on load.
phone.addEventListener('change', () => { setSearchOpen(false); setMenuOpen(false); });

// The day bar sticks right below the header, whatever its height, and an anchor lands below both (scroll-padding-top
// of base.css): both heights are measured, no fixed offset.
const dayBar = document.querySelector('.day-bar');
const measureStickies = () => {
  const root = document.documentElement.style;
  root.setProperty('--header-height', `${header.getBoundingClientRect().height}px`);
  root.setProperty('--daybar-height', `${dayBar ? dayBar.getBoundingClientRect().height : 0}px`);
};
const stickies = new ResizeObserver(measureStickies);
stickies.observe(header);
if (dayBar) stickies.observe(dayBar);

// ---- Location: a city, or "near me". The select sends its form at once; the server remembers the city. ----
// "Near me" asks the browser for the position only when the visitor picks it, never on load, and only after a short
// text says what it is for. The server receives it rounded, once, and keeps only the nearest city with cinemas.
const citySelect = document.getElementById('citySelect');
const nearForm = document.getElementById('nearForm');
const locationStatus = document.getElementById('locationStatus');
const nearConsent = document.getElementById('nearConsent');
let nearReturn = null;
let nearOpener = null;
const NEAR_ME = '__vicino';
let chosenLocation = citySelect.value;

if ('geolocation' in navigator && !citySelect.querySelector(`option[value="${NEAR_ME}"]`)) {
  citySelect.prepend(new Option(citySelect.dataset.nearLabel, NEAR_ME));
}

// The text first; the browser asks for the position only after "Use my location".
function offerPosition(returnTo, opener) {
  nearReturn = returnTo;
  nearOpener = opener;
  locationStatus.textContent = '';
  nearConsent.hidden = false;
  nearConsent.querySelector('[data-near-confirm]').focus();
}

function closeConsent({ restore }) {
  nearConsent.hidden = true;
  if (restore) citySelect.value = chosenLocation;
  (nearOpener && document.contains(nearOpener) ? nearOpener : citySelect).focus();
}

nearConsent.querySelector('[data-near-confirm]').addEventListener('click', () => {
  if (nearReturn) nearForm.elements.ritorno.value = nearReturn;
  closeConsent({ restore: false });
  askPosition();
});
nearConsent.querySelector('[data-near-cancel]').addEventListener('click', () => closeConsent({ restore: true }));
nearConsent.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') { e.stopPropagation(); closeConsent({ restore: true }); }
});

function askPosition() {
  locationStatus.textContent = t('topbar.nearMeWorking');
  navigator.geolocation.getCurrentPosition((position) => {
    nearForm.elements.lat.value = position.coords.latitude.toFixed(2);
    nearForm.elements.lon.value = position.coords.longitude.toFixed(2);
    nearForm.requestSubmit();
  }, () => {
    // Refused or not available: the previous choice stays, and the visitor is told why nothing changed.
    citySelect.value = chosenLocation;
    locationStatus.textContent = t('topbar.nearMeDenied');
  }, { maximumAge: 10 * 60 * 1000, timeout: 15 * 1000 });
}

// "Use my location" of the cinemas page: the same question, asked only when it is pressed.
if ('geolocation' in navigator) {
  for (const button of document.querySelectorAll('[data-near-me]')) {
    button.hidden = false;
    // The page comes back around the visitor, not to the place or the area it was showing.
    button.addEventListener('click', () => offerPosition(button.dataset.nearMe, button));
  }
}

citySelect.addEventListener('change', () => {
  if (citySelect.value === NEAR_ME) offerPosition(null, citySelect);
  else citySelect.form.requestSubmit();
});

// ---- Theme: switched without reloading; the same cookie as the form, so the server draws the next page in it. ----
function paintTheme() {
  const light = document.documentElement.dataset.theme === 'light';
  const label = t(light ? 'topbar.themeToDark' : 'topbar.themeToLight');
  for (const button of document.querySelectorAll('.theme-form button')) {
    button.value = light ? 'dark' : 'light';
    if (button.classList.contains('menu-pref')) button.textContent = label;
    else button.setAttribute('aria-label', label);
  }
  // The browser UI (mobile address bar) takes the color of the page.
  const pageColor = getComputedStyle(document.documentElement).getPropertyValue('--bg').trim();
  if (pageColor) document.querySelector('meta[name="theme-color"]')?.setAttribute('content', pageColor);
}
for (const form of document.querySelectorAll('.theme-form')) {
  form.addEventListener('submit', (e) => {
    e.preventDefault();
    const next = e.submitter?.value === 'light' ? 'light' : 'dark';
    document.documentElement.dataset.theme = next;
    document.cookie = `${THEME_COOKIE}=${next}; path=/; max-age=${ONE_YEAR_SECONDS}; samesite=lax${location.protocol === 'https:' ? '; secure' : ''}`;
    paintTheme();
  });
}

// ---- Search box in the header: films and cinemas ----
const liveInput = document.getElementById('liveQ');
const liveBox = document.getElementById('liveResults');
const searchArea = liveInput.closest('.tb-search');
let liveTimer = null;
let liveItems = [];
let liveIndex = -1;
let liveRequest = 0;

function closeLive() {
  clearTimeout(liveTimer);
  liveRequest += 1; // an answer still on its way is dropped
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
  return `<a class="live-item" id="live-option-${i}" role="option" aria-selected="false" tabindex="-1" href="${esc(item.href)}">${image}<span><strong>${esc(item.title)}</strong><br /><small>${esc(item.detail)}</small></span></a>`;
}
async function runLive() {
  const text = liveInput.value.trim();
  if (text.length < MIN_QUERY_LENGTH) { closeLive(); liveBox.innerHTML = ''; return; }
  liveIndex = -1;
  liveInput.removeAttribute('aria-activedescendant');
  const asked = ++liveRequest;
  try {
    // The server searches, in the language of the page, and sends the first films and cinemas.
    const response = await fetch(`/cerca?handler=suggest&q=${encodeURIComponent(text)}`, { headers: { Accept: 'application/json' } });
    if (!response.ok) throw new Error(`Search answered ${response.status}`);
    const items = await response.json();
    if (asked !== liveRequest) return; // a later search has already answered
    liveItems = Array.isArray(items) ? items : [];
    liveBox.innerHTML = liveItems.length
      ? liveItems.map(liveItemHtml).join('')
      : `<p class="live-empty">${esc(t('search.noResults'))}</p>`;
  } catch {
    if (asked !== liveRequest) return;
    liveItems = [];
    liveBox.innerHTML = `<p class="live-empty">${esc(t('error.unexpected'))}</p>`;
  }
  liveBox.hidden = false;
  liveInput.setAttribute('aria-expanded', 'true');
}
liveInput.addEventListener('input', () => {
  clearTimeout(liveTimer);
  liveTimer = setTimeout(runLive, 250);
});
liveInput.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') {
    if (!liveBox.hidden) { e.stopPropagation(); closeLive(); }
  } else if (e.key === 'Enter') {
    e.preventDefault();
    if (liveIndex >= 0 && liveItems[liveIndex]) location.href = liveItems[liveIndex].href;
    else if (liveInput.value.trim().length >= MIN_QUERY_LENGTH) location.href = searchUrl(liveInput.value.trim());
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
// the placeholder "Locandina non disponibile", a failed picture of the search by the initial of the title, and a failed
// background is simply removed.
function replaceBrokenImage(img) {
  const initial = img.dataset.initial || '?';
  const replaceWith = (className) => {
    const placeholder = document.createElement('span');
    placeholder.className = className;
    placeholder.setAttribute('aria-hidden', 'true');
    placeholder.textContent = initial;
    img.replaceWith(placeholder);
  };
  if (img.classList.contains('poster-art')) replaceWithPlaceholder(img);
  else if (img.classList.contains('result-poster')) replaceWith('result-poster ph');
  else if (img.closest('.live-item')) replaceWith('live-ph');
  else if (img.matches('.hero-art, .hero-poster, .hero-bg, .hero-fg')) {
    // Without any picture left, the frame of the picture goes too: the hero is not an empty box.
    const media = img.closest('.hero-media');
    img.remove();
    if (media && !media.querySelector('img')) media.remove();
  }
}
document.addEventListener('error', (event) => {
  if (event.target instanceof HTMLImageElement) replaceBrokenImage(event.target);
}, true);
// The pages drawn by the server can have images that failed before this script ran: they are replaced now.
for (const img of document.querySelectorAll('img')) {
  if (img.complete && img.naturalWidth === 0 && img.getAttribute('src')) replaceBrokenImage(img);
}

// ---- Start ----
async function fetchMessages(language) {
  const response = await fetch(`/i18n/${language}.json`);
  if (!response.ok) throw new Error(`Cannot load /i18n/${language}.json (${response.status})`);
  return response.json();
}

async function start() {
  // A page saved for later can be in the theme of before: the cookie has the last choice.
  const theme = themeOfCookies(document.cookie);
  const changed = theme !== null && theme !== document.documentElement.dataset.theme;
  if (changed) document.documentElement.dataset.theme = theme;
  try {
    await loadLanguage(pickLanguage(document.documentElement.lang), fetchMessages);
  } catch {
    // Without translations the keys are shown as they are, which is visible and still usable.
  }
  if (changed) paintTheme();
  await renderPage();
}
start();
reloadWhenOnline();
registerServiceWorker();
