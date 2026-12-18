// The service worker: it lets the site open without a connection. Registered by /js/pwa.js, it sees every request of
// the pages. With a connection nothing gets old: pages and files always come from the network, and a copy is kept only
// for when the network fails. Film images alone come from the copy first, because the image of an address never changes.
// A classic script, not a module: not every browser accepts a module here. Tests: web/tests/sw.test.mjs.

const STATIC = 'cp-static-v1';
const PAGES = 'cp-pages-v1';
const IMAGES = 'cp-images-v1';
const MAX_PAGES = 40;
const MAX_IMAGES = 150;
const OFFLINE_PAGE = '/senza-rete';
const IMAGE_PATH = '/immagini/';
const ASSET_PATHS = ['/css/', '/js/', '/assets/', '/i18n/', '/vendor/', '/v/'];
// The pages ask for the files of their version, /v/<version>/css/base.css; the copy is kept under /css/base.css, so a
// page of any version finds it without a connection and the copies of old versions do not pile up.
const VERSIONED = /^\/v\/[^/]+(?=\/)/;

// Saved at once, so the first page without a connection has its styles, scripts, fonts and texts.
const PRECACHE = [
  OFFLINE_PAGE,
  '/css/fonts.css', '/css/variables.css', '/css/base.css', '/css/layout.css', '/css/components.css', '/css/pages.css',
  '/css/responsive.css',
  '/js/app.js', '/js/dates.js', '/js/film.js', '/js/filters.js', '/js/home.js', '/js/i18n.js', '/js/mappa.js', '/js/panels.js', '/js/poster.js',
  '/js/pwa.js', '/js/util.js',
  '/i18n/it.json', '/i18n/en.json',
  '/assets/logo_header_dark.svg', '/assets/logo_header_light.svg', '/assets/tmdb.svg',
  '/assets/fonts/bricolage-grotesque-latin-400-normal.woff2', '/assets/fonts/bricolage-grotesque-latin-ext-400-normal.woff2',
  '/assets/fonts/bricolage-grotesque-latin-700-normal.woff2', '/assets/fonts/bricolage-grotesque-latin-ext-700-normal.woff2',
  '/assets/fonts/dela-gothic-one-latin-400-normal.woff2', '/assets/fonts/dela-gothic-one-latin-ext-400-normal.woff2',
];

// Only these pages are saved. The searches of the visitor (/cerca, and ?q= elsewhere) are not.
const PAGE_PATHS = /^\/(?:$|film(?:\/|$)|cinema(?:\/|$)|come-funziona$|segnala-un-errore$|informazioni-sui-dati$|privacy-e-cookie$)/;

// The layout draws the notice hidden, with the time the page was drawn; a saved page shows it.
const HIDDEN_NOTICE = 'id="offlineNotice" hidden';
const SHOWN_NOTICE = 'id="offlineNotice"';

const ANY_VARY = { ignoreVary: true };

/** The calendar day in Rome, such as "2026-12-17": the day the showtimes of a page belong to. */
function romeDay(moment) {
  return new Intl.DateTimeFormat('en-CA', { timeZone: 'Europe/Rome', year: 'numeric', month: '2-digit', day: '2-digit' }).format(moment);
}

/** True when the server sent the response today. Without a date it is old. */
function isOfToday(response) {
  const sent = Date.parse(response.headers.get('Date') || '');
  return !Number.isNaN(sent) && romeDay(sent) === romeDay(Date.now());
}

function canKeepPage(url, response) {
  return PAGE_PATHS.test(url.pathname) && !url.searchParams.has('q')
    && response.status === 200
    && (response.headers.get('Content-Type') || '').startsWith('text/html')
    && !(response.headers.get('Cache-Control') || '').includes('no-store');
}

/** Keeps the newest entries: a cache gives its keys from the oldest. */
async function trim(cache, max) {
  const keys = await cache.keys();
  await Promise.all(keys.slice(0, Math.max(0, keys.length - max)).map((key) => cache.delete(key, ANY_VARY)));
}

async function keepPage(url, response) {
  const cache = await caches.open(PAGES);
  for (const key of await cache.keys()) {
    const saved = await cache.match(key, ANY_VARY);
    if (saved && !isOfToday(saved)) await cache.delete(key, ANY_VARY);
  }
  const address = url.pathname + url.search;
  await cache.delete(address, ANY_VARY); // so that it goes back in as the newest
  await cache.put(address, response);
  await trim(cache, MAX_PAGES);

  // The page for "no connection" is renewed once a day, so it follows the new versions of the site.
  const files = await caches.open(STATIC);
  const offline = await files.match(OFFLINE_PAGE, ANY_VARY);
  if (!offline || !isOfToday(offline)) await renewOfflinePage();
}

async function renewOfflinePage() {
  const response = await fetch(OFFLINE_PAGE);
  if (response.status === 200) await (await caches.open(STATIC)).put(OFFLINE_PAGE, response);
}

async function offlinePage() {
  return (await (await caches.open(STATIC)).match(OFFLINE_PAGE, ANY_VARY)) || Response.error();
}

/** The page saved today, with its notice in view; without the notice old times would look current, so it is not shown. */
async function savedPage(url) {
  const cache = await caches.open(PAGES);
  const saved = await cache.match(url.pathname + url.search, ANY_VARY);
  if (!saved || !isOfToday(saved)) return null;
  const html = await saved.text();
  if (!html.includes(HIDDEN_NOTICE)) return null;
  return new Response(html.replace(HIDDEN_NOTICE, SHOWN_NOTICE), { headers: { 'Content-Type': 'text/html; charset=utf-8' } });
}

/** Saving is extra: when it fails (a full disk, for example) the visitor must not notice. */
function later(event, work) {
  event.waitUntil(work.catch(() => {}));
}

async function answerPage(event, url) {
  let response;
  try {
    response = await fetch(event.request);
  } catch {
    return (await savedPage(url)) || offlinePage();
  }
  if (canKeepPage(url, response)) later(event, keepPage(url, response.clone()));
  return response;
}

async function answerAsset(event, url) {
  const address = url.pathname.replace(VERSIONED, '') + url.search;
  let response;
  try {
    response = await fetch(event.request);
  } catch (error) {
    const saved = await (await caches.open(STATIC)).match(address, ANY_VARY);
    if (saved) return saved;
    throw error;
  }
  if (response.status === 200) {
    const copy = response.clone();
    later(event, caches.open(STATIC).then((cache) => cache.put(address, copy)));
  }
  return response;
}

async function answerImage(event, url) {
  const cache = await caches.open(IMAGES);
  const saved = await cache.match(url.pathname, ANY_VARY);
  if (saved) return saved;
  const response = await fetch(event.request);
  if (response.status === 200) {
    later(event, cache.put(url.pathname, response.clone()).then(() => trim(cache, MAX_IMAGES)));
  }
  return response;
}

/** A new language, theme, city or followed cinema: the saved pages were drawn for the old choice. */
async function answerPreferences(event) {
  let response;
  try {
    response = await fetch(event.request);
  } catch (error) {
    if (event.request.mode === 'navigate') return offlinePage();
    throw error;
  }
  await caches.delete(PAGES).catch(() => {});
  later(event, renewOfflinePage());
  return response;
}

self.addEventListener('install', (event) => {
  event.waitUntil((async () => {
    await (await caches.open(STATIC)).addAll(PRECACHE);
    // The home opens the installed app, so it is saved even before the second visit. Not having it is not an error.
    const home = new URL('/', self.location.origin);
    await fetch('/').then((response) => (canKeepPage(home, response) ? keepPage(home, response) : undefined)).catch(() => {});
    await self.skipWaiting();
  })());
});

self.addEventListener('activate', (event) => {
  event.waitUntil((async () => {
    const current = new Set([STATIC, PAGES, IMAGES]);
    const old = (await caches.keys()).filter((name) => name.startsWith('cp-') && !current.has(name));
    await Promise.all(old.map((name) => caches.delete(name)));
    await self.clients.claim();
  })());
});

self.addEventListener('fetch', (event) => {
  const { request } = event;
  const url = new URL(request.url);
  if (url.origin !== self.location.origin) return; // the map and the trailer go straight to their sites
  if (request.method === 'POST' && url.pathname === '/preferenze') event.respondWith(answerPreferences(event));
  else if (request.method !== 'GET') return;
  else if (request.mode === 'navigate') event.respondWith(answerPage(event, url));
  else if (url.pathname.startsWith(IMAGE_PATH)) event.respondWith(answerImage(event, url));
  else if (ASSET_PATHS.some((path) => url.pathname.startsWith(path))) event.respondWith(answerAsset(event, url));
});
