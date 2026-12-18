// The service worker, run as it is with a cache and a network of this file: what it saves, and what it shows without a
// connection.
import test from 'node:test';
import assert from 'node:assert/strict';
import vm from 'node:vm';
import { readdirSync, readFileSync } from 'node:fs';
import { themeOfCookies } from '../js/pwa.js';

const ORIGIN = 'https://site.test';
const DAY = 24 * 60 * 60 * 1000;
const source = readFileSync(new URL('../sw.js', import.meta.url), 'utf8');
const layout = readFileSync(new URL('../../src/CinePosto.Web/Pages/Shared/_Layout.cshtml', import.meta.url), 'utf8');
const precache = [...source.match(/const PRECACHE = \[([\s\S]*?)\];/)[1].matchAll(/'([^']+)'/g)].map((m) => m[1]);

const page = (text, { sent = Date.now(), status = 200, headers = {} } = {}) => new Response(
  `<html><body><div id="offlineNotice" hidden>notice</div>${text}</body></html>`,
  { status, headers: { 'Content-Type': 'text/html; charset=utf-8', Date: new Date(sent).toUTCString(), ...headers } });

class FakeCache {
  entries = new Map();
  key = (request) => new URL(typeof request === 'string' ? request : request.url, ORIGIN).href;
  async match(request) { return this.entries.get(this.key(request))?.clone(); }
  async put(request, response) { this.entries.set(this.key(request), response); }
  async delete(request) { return this.entries.delete(this.key(request)); }
  async keys() { return [...this.entries.keys()].map((url) => ({ url })); }
}

/** Starts the worker. `site.answer(path)` is the server; `site.down` cuts the connection. */
function start() {
  const stores = new Map();
  const listeners = {};
  const site = { down: false, asked: [], answer: (path) => page(`page ${path}`) };
  const fetch = async (request) => {
    const url = new URL(typeof request === 'string' ? request : request.url, ORIGIN);
    site.asked.push(url.pathname + url.search);
    if (site.down) throw new TypeError('no connection');
    return site.answer(url.pathname + url.search);
  };
  const caches = {
    open: async (name) => {
      if (!stores.has(name)) {
        const cache = new FakeCache();
        cache.addAll = async (paths) => { for (const path of paths) await cache.put(path, await fetch(path)); };
        stores.set(name, cache);
      }
      return stores.get(name);
    },
    keys: async () => [...stores.keys()],
    delete: async (name) => stores.delete(name),
  };
  const self = {
    location: { origin: ORIGIN },
    skipWaiting: async () => {},
    clients: { claim: async () => {} },
    addEventListener: (name, listener) => { listeners[name] = listener; },
  };
  const context = vm.createContext({ self, caches, fetch, Response, URL });
  vm.runInContext(source, context);

  const run = async (name, event = {}) => {
    const work = [];
    let answer;
    listeners[name]({ ...event, waitUntil: (p) => work.push(p), respondWith: (p) => { answer = p; } });
    try { return await answer; } finally { for (const p of work) await p; }
  };
  const ask = (path, { method = 'GET', mode = 'no-cors' } = {}) => run('fetch', { request: { url: new URL(path, ORIGIN).href, method, mode } });
  return { site, stores, context, run, ask, open: (path) => ask(path, { mode: 'navigate' }) };
}

const saved = (worker) => [...(worker.stores.get('cp-pages-v1')?.entries.keys() ?? [])].map((url) => url.slice(ORIGIN.length));

test('every style of the layout, every script and every font is saved at once', () => {
  const styles = [...layout.matchAll(/rel="stylesheet" href="@Assets\.Url\("([^"]+)"\)"/g)].map((m) => m[1]);
  const scripts = readdirSync(new URL('../js/', import.meta.url)).map((f) => `/js/${f}`);
  const fonts = readdirSync(new URL('../assets/fonts/', import.meta.url)).filter((f) => f.endsWith('.woff2')).map((f) => `/assets/fonts/${f}`);
  assert.ok(styles.length > 0 && fonts.length > 0);
  for (const path of [...styles, ...scripts, ...fonts]) assert.ok(precache.includes(path), `${path} is not in PRECACHE`);
});

test('the notice that the worker looks for is in the layout', () => {
  assert.match(layout, /id="offlineNotice" hidden>/);
});

test('installing saves the files, the page for "no connection" and the home', async () => {
  const worker = start();
  await worker.run('install');
  worker.site.down = true;
  assert.match(await (await worker.open('/')).text(), /page \/</);
  assert.match(await (await worker.open('/film/never-seen')).text(), /page \/senza-rete</);
});

test('with a connection the page always comes from the network', async () => {
  const worker = start();
  await worker.open('/film');
  worker.site.answer = () => page('new times');
  const text = await (await worker.open('/film')).text();
  assert.match(text, /new times/);
  assert.match(text, /id="offlineNotice" hidden/);
});

test('without a connection a page of today is shown with its notice', async () => {
  const worker = start();
  await worker.open('/cinema?catena=uci#top');
  worker.site.down = true;
  const response = await worker.open('/cinema?catena=uci');
  const text = await response.text();
  assert.match(text, /page \/cinema\?catena=uci/);
  assert.match(text, /id="offlineNotice">notice/);
  assert.match(response.headers.get('Content-Type'), /^text\/html/);
});

test('a page of another day is not shown, and the next saved page deletes it', async () => {
  const worker = start();
  await worker.run('install');
  worker.site.answer = (path) => page(`old ${path}`, { sent: Date.now() - DAY });
  await worker.open('/film');
  worker.site.down = true;
  assert.match(await (await worker.open('/film')).text(), /page \/senza-rete</);
  worker.site.down = false;
  worker.site.answer = (path) => page(`page ${path}`);
  await worker.open('/cinema');
  assert.deepEqual(saved(worker).sort(), ['/', '/cinema']);
});

test('the day is the one of Rome', () => {
  const { romeDay } = start().context;
  assert.equal(romeDay(Date.parse('2026-12-17T22:59:00Z')), '2026-12-17');
  assert.equal(romeDay(Date.parse('2026-12-17T23:00:00Z')), '2026-12-18');
  assert.equal(romeDay(Date.parse('2026-07-01T22:00:00Z')), '2026-07-02');
});

test('a page without the notice, or without a date, is never shown as saved', async () => {
  const worker = start();
  await worker.run('install');
  worker.site.answer = (path) => (path === '/film'
    ? new Response('<html>times</html>', { headers: { 'Content-Type': 'text/html', Date: new Date().toUTCString() } })
    : new Response('<div id="offlineNotice" hidden>', { headers: { 'Content-Type': 'text/html' } }));
  await worker.open('/film');
  await worker.open('/cinema');
  worker.site.down = true;
  for (const path of ['/film', '/cinema']) assert.match(await (await worker.open(path)).text(), /senza-rete/);
});

test('searches, errors and other addresses are not saved', async () => {
  const worker = start();
  for (const path of ['/cerca?q=lago', '/cinema?q=terni', '/promemoria/ics?film=x', '/health', '/filmati']) await worker.open(path);
  worker.site.answer = () => page('gone', { status: 404 });
  await worker.open('/film/gone');
  worker.site.answer = () => page('private', { headers: { 'Cache-Control': 'no-store' } });
  await worker.open('/film/private');
  assert.deepEqual(saved(worker), []);
});

test('only the newest pages stay', async () => {
  const worker = start();
  for (let i = 0; i < 41; i += 1) await worker.open(`/film/n${i}`);
  await worker.open('/film/n1'); // opened again: now the newest
  await worker.open('/film/n41');
  const kept = saved(worker);
  assert.equal(kept.length, 40);
  assert.ok(kept.includes('/film/n1') && !kept.includes('/film/n0') && !kept.includes('/film/n2'));
});

test('a new choice deletes the saved pages and draws the page for "no connection" again', async () => {
  const worker = start();
  await worker.run('install');
  await worker.open('/film');
  worker.site.answer = (path) => page(`english ${path}`);
  await worker.ask('/preferenze', { method: 'POST', mode: 'navigate' });
  assert.deepEqual(saved(worker), []);
  worker.site.down = true;
  assert.match(await (await worker.open('/film')).text(), /english \/senza-rete/);
  assert.match(await (await worker.ask('/preferenze', { method: 'POST', mode: 'navigate' })).text(), /english \/senza-rete/);
});

test('files come from the network, and from the copy without it', async () => {
  const worker = start();
  worker.site.answer = () => new Response('one');
  await worker.ask('/css/base.css');
  worker.site.answer = () => new Response('two');
  assert.equal(await (await worker.ask('/css/base.css')).text(), 'two');
  worker.site.down = true;
  assert.equal(await (await worker.ask('/css/base.css')).text(), 'two');
  await assert.rejects(worker.ask('/css/unknown.css'));
});

test('a file of a version is kept at its plain address, and opens without a connection in any version', async () => {
  const worker = start();
  worker.site.answer = () => new Response('new');
  assert.equal(await (await worker.ask('/v/abc123/css/base.css')).text(), 'new');
  assert.deepEqual(worker.site.asked, ['/v/abc123/css/base.css']);
  const kept = [...worker.stores.get('cp-static-v1').entries.keys()].map((url) => url.slice(ORIGIN.length));
  assert.deepEqual(kept, ['/css/base.css']);
  worker.site.down = true;
  assert.equal(await (await worker.ask('/v/old999/css/base.css')).text(), 'new');
  assert.equal(await (await worker.ask('/css/base.css')).text(), 'new');
});

test('a film image is asked once, and a missing one is not kept', async () => {
  const worker = start();
  worker.site.answer = () => new Response('', { status: 404 });
  await worker.ask('/immagini/a');
  worker.site.answer = () => new Response('image');
  await worker.ask('/immagini/a');
  assert.equal(await (await worker.ask('/immagini/a')).text(), 'image');
  assert.equal(worker.site.asked.length, 2);
});

test('other sites, the api and other forms are left alone', async () => {
  const worker = start();
  for (const path of ['https://tile.openstreetmap.org/1/1/1.png', '/api/v1/films', '/cerca?handler=suggest&q=la']) {
    assert.equal(await worker.ask(path), undefined);
  }
  assert.equal(await worker.ask('/altro', { method: 'POST' }), undefined);
  assert.deepEqual(worker.site.asked, []);
});

test('a new version deletes the caches of the old ones, and no others', async () => {
  const worker = start();
  for (const name of ['cp-static-v0', 'cp-pages-v1', 'other']) worker.stores.set(name, new FakeCache());
  await worker.run('activate');
  assert.deepEqual([...worker.stores.keys()], ['cp-pages-v1', 'other']);
});

test('the theme is read from its own cookie only', () => {
  assert.equal(themeOfCookies('a=1; cp_theme=light; b=2'), 'light');
  assert.equal(themeOfCookies('cp_theme=dark'), 'dark');
  assert.equal(themeOfCookies('cp_theme=auto; b=2'), 'auto');
  assert.equal(themeOfCookies('x_cp_theme=light; cp_theme=blue'), null);
  assert.equal(themeOfCookies(''), null);
});
