// The map of the cinemas, next to the list that the server draws (Pages/Cinemas.cshtml). Each row of the list says
// where its cinema is, and holds the card that the map shows when the cinema is chosen. Without the map the rows are
// links to the cinemas, so the page works all the same.
// The library (Leaflet with its cluster plugin) is served by the app: web/vendor/README.md. The images come from the
// address in data-tiles; nothing is loaded ahead of what is on screen, as the policy of OpenStreetMap asks.
import { bindFilters } from './filters.js';
import { t } from './i18n.js';
import { bindPanels } from './panels.js';
import { ICONS, esc, scrollBehavior } from './util.js';

const ATTRIBUTION_URL = 'https://www.openstreetmap.org/copyright';
const ITALY = [[36.6, 6.6], [47.1, 18.6]];
const CITY_ZOOM = 11;
const CINEMA_ZOOM = 14;
const MAX_ZOOM = 19;
// The choices that a search of another area keeps. A place and a radius would work against the area.
const KEPT_IN_AREA = ['catena', 'oggi', 'ordina'];
// A round of 44px and a tail of 10px under it, whose tip is the place of the cinema.
const PIN_SIZE = [44, 54];
const PIN_TIP = [22, 54];
const CHAINS = new Set(['uci', 'the-space']);

/**
 * The inside of the pin of a cinema: its logo on the ground it was drawn for, else its initials, in a round with a tail.
 * A chain keeps its color; the others stay neutral. The name is said by the pin itself (aria-label), so all of this is
 * hidden.
 */
export function pinHtml({ chain, logo, plate, monogram }) {
  const kind = CHAINS.has(chain) ? chain : 'independent';
  const ground = plate === 'light' || plate === 'dark' ? ` class="logo-on-${plate}"` : '';
  const face = logo ? `<img src="${esc(logo)}" alt=""${ground} width="44" height="44" />` : esc(monogram || '');
  return `<span class="map-pin-body" aria-hidden="true"><span class="map-pin-disc chain-${kind}">${face}</span><span class="map-pin-tail"></span></span>`;
}

/** What the pin shows, read from the round of the row that the server drew. */
function pinFace(row) {
  const avatar = row.querySelector('.cinema-avatar');
  const chain = [...(avatar?.classList || [])].find((name) => name.startsWith('chain-'))?.slice('chain-'.length);
  const img = avatar?.querySelector('img');
  const plate = [...(img?.classList || [])].find((name) => name.startsWith('logo-on-'))?.slice('logo-on-'.length);
  return { chain, logo: img?.getAttribute('src'), plate, monogram: avatar?.textContent.trim() };
}

/** The numbers of a list such as "12.1,42.9,12.7,43.3", or null when there are not exactly `count` of them. */
export function readNumbers(text, count) {
  const numbers = (text || '').split(',').map((part) => (part.trim() === '' ? NaN : Number(part)));
  return numbers.length === count && numbers.every(Number.isFinite) ? numbers : null;
}

/** The address of the map that searches the given area, with the filters of the current address. */
export function areaAddress(search, { west, south, east, north }) {
  const current = new URLSearchParams(search);
  const params = new URLSearchParams();
  for (const name of KEPT_IN_AREA) for (const value of current.getAll(name)) if (value) params.append(name, value);
  // Zoomed all the way out the map shows more than the Earth.
  const limit = (value, max) => Number(Math.min(max, Math.max(-max, value)).toFixed(4));
  const area = [limit(west, 180), limit(south, 90), limit(east, 180), limit(north, 90)].join(',');
  params.set('vista', 'mappa');
  return `/cinema?${params}&area=${area}`;
}

export function enhanceMap(view) {
  const stage = view.querySelector('#mapStage');
  const list = view.querySelector('#mapList');
  const status = stage.querySelector('.map-status');
  const cardBox = stage.querySelector('.map-selected');
  stage.hidden = false;
  const leaflet = window.L;
  if (!leaflet?.markerClusterGroup) {
    stage.classList.add('is-unavailable');
    status.textContent = t('map.unavailable');
    return;
  }

  const calm = scrollBehavior() === 'auto';
  const map = leaflet.map('map', {
    zoomControl: false, scrollWheelZoom: false, maxZoom: MAX_ZOOM, zoomAnimation: !calm, fadeAnimation: !calm, markerZoomAnimation: !calm,
  });
  map.attributionControl.setPrefix(false);
  leaflet.control.zoom({ zoomInTitle: t('map.zoomIn'), zoomOutTitle: t('map.zoomOut') }).addTo(map);
  // The wheel scrolls the page until the visitor uses the map.
  map.on('focus', () => map.scrollWheelZoom.enable());
  map.on('blur', () => map.scrollWheelZoom.disable());

  // The tile servers of OpenStreetMap refuse requests without a Referer: the origin of the site is always sent, whatever
  // the policy of the page becomes. Tiles are asked only for what is on screen (no prefetch, no extra buffer).
  const tiles = leaflet.tileLayer(stage.dataset.tiles, {
    maxZoom: MAX_ZOOM,
    referrerPolicy: 'strict-origin-when-cross-origin',
    keepBuffer: 1,
    attribution: `<a href="${ATTRIBUTION_URL}" target="_blank" rel="noopener">${t('map.attribution')}</a>`,
  });
  // One missing image is not a problem; a map without any is, and the visitor is told that the list still works.
  let drawn = false;
  tiles.on('tileload', () => {
    if (!drawn && status.textContent === t('map.unavailable')) status.textContent = '';
    drawn = true;
  });
  tiles.on('tileerror', () => { if (!drawn) status.textContent = t('map.unavailable'); });

  const pins = leaflet.markerClusterGroup({
    showCoverageOnHover: false,
    maxClusterRadius: 50,
    animate: !calm,
    iconCreateFunction: (cluster) => leaflet.divIcon({
      className: 'map-cluster',
      html: `<span aria-hidden="true">${cluster.getChildCount()}</span><span class="sr-only">${t('map.cluster', { count: cluster.getChildCount() })}</span>`,
      iconSize: [48, 48],
    }),
  });

  const cinemas = new Map();
  let chosen = null;

  function paint(cinema) {
    const on = cinema.slug === chosen;
    cinema.row.setAttribute('aria-pressed', String(on));
    const pin = cinema.marker.getElement();
    if (pin) {
      // The library makes the pin a button that the keyboard reaches; here it gets its name and its state.
      pin.setAttribute('aria-label', cinema.name);
      pin.setAttribute('aria-pressed', String(on));
    }
    cinema.marker.setZIndexOffset(on ? 1000 : 0);
  }

  function readList() {
    pins.clearLayers();
    cinemas.clear();
    for (const row of list.querySelectorAll('[data-cinema]')) {
      const marker = leaflet.marker([Number(row.dataset.lat), Number(row.dataset.lon)], {
        icon: leaflet.divIcon({ className: 'map-pin', html: pinHtml(pinFace(row)), iconSize: PIN_SIZE, iconAnchor: PIN_TIP }),
      });
      const cinema = { slug: row.dataset.cinema, name: row.dataset.name, row, marker, card: row.parentElement.querySelector('.map-card') };
      cinemas.set(cinema.slug, cinema);
      marker.on('add', () => paint(cinema));
      marker.on('click', () => choose(cinema.slug));
      // With the map, a row chooses its cinema: the link to the programme is in the card.
      row.setAttribute('role', 'button');
      paint(cinema);
    }
    pins.addLayers([...cinemas.values()].map((cinema) => cinema.marker));
  }

  function showCard(cinema) {
    cardBox.replaceChildren();
    if (!cinema) return;
    const card = cinema.card.cloneNode(true);
    card.hidden = false;
    const close = document.createElement('button');
    close.type = 'button';
    close.className = 'map-card-close';
    close.setAttribute('aria-label', t('map.closeCard'));
    close.innerHTML = ICONS.x;
    close.addEventListener('click', () => { const { row } = cinema; choose(null); row.focus({ preventScroll: true }); });
    card.append(close);
    cardBox.append(card);
  }

  /** Brings the pin of the chosen cinema out of its cluster and above the card. */
  function reveal(cinema) {
    pins.zoomToShowLayer(cinema.marker, () => {
      if (cinema.slug !== chosen) return;
      map.panInside(cinema.marker.getLatLng(), { paddingTopLeft: [40, 120], paddingBottomRight: [40, cardBox.offsetHeight + 60], animate: !calm });
    });
  }

  function choose(slug, { fromList = false } = {}) {
    const before = cinemas.get(chosen);
    const cinema = cinemas.get(slug) ?? null;
    chosen = cinema?.slug ?? null;
    if (before) paint(before);
    showCard(cinema);
    if (!cinema) return;
    paint(cinema);
    reveal(cinema);
    if (fromList) {
      // On phones the map is above the list.
      stage.scrollIntoView({ behavior: scrollBehavior(), block: 'nearest' });
    } else if (list.scrollHeight > list.clientHeight) {
      // Only the list moves, never the page.
      const offset = cinema.row.getBoundingClientRect().top - list.getBoundingClientRect().top;
      list.scrollTo({ top: list.scrollTop + offset - (list.clientHeight - cinema.row.offsetHeight) / 2, behavior: scrollBehavior() });
    }
  }

  list.addEventListener('click', (event) => {
    const row = event.target.closest('[data-cinema]');
    if (!row || event.ctrlKey || event.metaKey || event.shiftKey) return; // a new tab still opens the cinema
    event.preventDefault();
    choose(row.dataset.cinema, { fromList: true });
  });
  list.addEventListener('keydown', (event) => {
    const row = event.target.closest('[data-cinema]');
    if (!row || event.key !== ' ') return;
    event.preventDefault();
    choose(row.dataset.cinema, { fromList: true });
  });
  stage.addEventListener('keydown', (event) => {
    if (event.key === 'Escape' && chosen) cardBox.querySelector('.map-card-close').click();
  });

  // Another area: the server draws the page for it, and the parts that depend on the search are replaced. The map stays
  // where it is.
  const searchButton = stage.querySelector('[data-search-area]');
  searchButton.addEventListener('click', async () => {
    const bounds = map.getBounds();
    const address = areaAddress(location.search, {
      west: bounds.getWest(), south: bounds.getSouth(), east: bounds.getEast(), north: bounds.getNorth(),
    });
    searchButton.disabled = true;
    status.textContent = t('map.searching');
    try {
      const response = await fetch(address);
      if (!response.ok) throw new Error(`Cannot load the area (${response.status})`);
      const page = new DOMParser().parseFromString(await response.text(), 'text/html');
      for (const part of view.querySelectorAll('[data-swap]')) {
        const fresh = page.querySelector(`[data-swap="${part.dataset.swap}"]`);
        part.innerHTML = fresh.innerHTML;
        if (fresh.hasAttribute('action')) part.setAttribute('action', fresh.getAttribute('action'));
        bindPanels(part);
        bindFilters(part);
      }
      history.replaceState(null, '', address);
      // The forms of the header come back to the address of the page, which has just changed.
      for (const field of document.querySelectorAll('input[name="ritorno"]')) field.value = address;
      status.textContent = '';
      const kept = chosen;
      readList();
      if (!cinemas.has(kept)) choose(null);
    } catch {
      status.textContent = t('map.searchFailed');
    } finally {
      searchButton.disabled = false;
      searchButton.focus({ preventScroll: true });
    }
  });

  if ('geolocation' in navigator) {
    const locate = stage.querySelector('[data-locate]');
    locate.hidden = false;
    locate.addEventListener('click', () => {
      status.textContent = t('topbar.nearMeWorking');
      navigator.geolocation.getCurrentPosition(({ coords }) => {
        status.textContent = '';
        map.setView([coords.latitude, coords.longitude], CITY_ZOOM + 1, { animate: !calm });
      }, () => { status.textContent = t('topbar.nearMeDenied'); }, { maximumAge: 10 * 60 * 1000, timeout: 15 * 1000 });
    });
  }

  // Where the map starts: the searched area, else the cinemas found, else around the visitor, else Italy.
  readList();
  const area = readNumbers(stage.dataset.area, 4);
  const from = readNumbers(stage.dataset.from, 2);
  const wanted = cinemas.get(stage.dataset.wanted);
  if (wanted) map.setView(wanted.marker.getLatLng(), CINEMA_ZOOM);
  else if (area) {
    // Slightly smaller, so that the same area gives the same zoom and not the one before.
    map.fitBounds(leaflet.latLngBounds([area[1], area[0]], [area[3], area[2]]).pad(-0.02), { animate: false });
  } else if (cinemas.size) {
    map.fitBounds([...cinemas.values()].map((c) => c.marker.getLatLng()), { paddingTopLeft: [40, 90], paddingBottomRight: [40, 40], maxZoom: CINEMA_ZOOM, animate: false });
  } else if (from) map.setView(from, CITY_ZOOM);
  else map.fitBounds(ITALY, { animate: false });
  tiles.addTo(map);
  pins.addTo(map);
  if (wanted) choose(wanted.slug);
  view._cleanup = () => map.remove();
}
