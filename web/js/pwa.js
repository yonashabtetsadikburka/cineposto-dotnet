// The site as an app: registers the service worker (/sw.js), which keeps the pages of the day for when there is no
// connection. A browser without it, or an address without HTTPS, uses the site as before.

/** Registers the service worker once the page has loaded, so it never slows the first visit down. */
export function registerServiceWorker() {
  if (!('serviceWorker' in navigator)) return;
  const register = () => navigator.serviceWorker.register('/sw.js').catch((error) => console.warn('No offline pages:', error));
  if (document.readyState === 'complete') register();
  else window.addEventListener('load', register, { once: true });
}

/** The page "no connection" stands at the address the visitor asked for: it loads again when the connection is back. */
export function reloadWhenOnline() {
  if (document.body.dataset.page === 'offline') window.addEventListener('online', () => location.reload(), { once: true });
}

/** The theme in the cookies ("dark", "light" or "auto"), or null when none was chosen. */
export function themeOfCookies(cookies) {
  return /(?:^|;\s*)cp_theme=(dark|light|auto)(?:;|$)/.exec(cookies || '')?.[1] ?? null;
}
