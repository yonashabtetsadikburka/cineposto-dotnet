// The panels that open from a button. Opening, Esc, a click outside and the top layer are those of the native popover,
// so a panel works without this module; here it is placed next to its button and the button says if it is open.
// On phones a panel is a sheet at the bottom of the screen, and the styles place it. Browsers without popover (Safari
// before 17) get the same from emulatePopovers, below.
const GAP = 8;
const MARGIN = 16;
const LOWEST_HEIGHT = 240;

/** Where a panel of the given width goes: under its button, inside the screen. All in pixels of the viewport. */
export function panelPlace(button, width, screen) {
  const top = Math.max(MARGIN, Math.min(button.bottom + GAP, screen.height - LOWEST_HEIGHT - MARGIN));
  return {
    left: Math.max(MARGIN, Math.min(button.left, screen.width - width - MARGIN)),
    top,
    maxHeight: screen.height - top - MARGIN,
  };
}

function bindPanel(panel) {
  const openers = [...document.querySelectorAll(`[popovertarget="${panel.id}"]:not([popovertargetaction="hide"])`)];
  const main = openers[0];
  if (!main) return;
  let opener = main;

  const place = () => {
    const { left, top, maxHeight } = panelPlace(main.getBoundingClientRect(), panel.offsetWidth, { width: document.documentElement.clientWidth, height: innerHeight });
    panel.style.setProperty('--panel-left', `${left}px`);
    panel.style.setProperty('--panel-top', `${top}px`);
    panel.style.setProperty('--panel-height', `${maxHeight}px`);
  };

  for (const button of openers) button.addEventListener('click', () => { opener = button; });
  panel.addEventListener('beforetoggle', (e) => {
    // The frame callback runs when the panel has its size and before it is painted.
    if (e.newState === 'open') requestAnimationFrame(place);
  });
  panel.addEventListener('toggle', (e) => {
    const open = e.newState === 'open';
    for (const button of openers) button.setAttribute('aria-expanded', String(open));
    const listen = open ? addEventListener : removeEventListener;
    listen('resize', place);
    listen('scroll', place, { passive: true });
    // The browser gives the focus back after Esc or the close button; after a click on an empty place nothing has it.
    if (!open && document.activeElement === document.body) opener.focus({ preventScroll: true });
  });
}

/** True when the browser has the popover of HTML: Safari 17, Chrome 114, Firefox 125 and later. */
export const hasPopover = () => typeof HTMLElement !== 'undefined' && 'popover' in HTMLElement.prototype;

function toggleEvent(type, open) {
  const event = new Event(type);
  event.newState = open ? 'open' : 'closed';
  event.oldState = open ? 'closed' : 'open';
  return event;
}

/**
 * For browsers without popover, which know neither the attribute nor popovertarget: the styles keep the panels hidden
 * (components.css), and here a button opens or closes its panel, a touch outside or Esc closes it, and one panel opens
 * at a time. The panel gets is-open and the same beforetoggle and toggle events as from the browser, so bindPanel works
 * the same. One listener for the whole document: it also serves the panels that arrive later (mappa.js).
 */
export function emulatePopovers(doc = document) {
  const openers = new WeakMap();
  const isOpen = (panel) => panel.classList.contains('is-open');

  const hide = (panel) => {
    if (!isOpen(panel)) return;
    const hadFocus = panel.contains(doc.activeElement);
    panel.dispatchEvent(toggleEvent('beforetoggle', false));
    panel.classList.remove('is-open');
    panel.dispatchEvent(toggleEvent('toggle', false));
    if (hadFocus) openers.get(panel)?.focus({ preventScroll: true });
  };

  const show = (panel, button) => {
    if (isOpen(panel)) return;
    for (const other of doc.querySelectorAll('.panel.is-open')) hide(other);
    openers.set(panel, button);
    panel.dispatchEvent(toggleEvent('beforetoggle', true));
    panel.classList.add('is-open');
    panel.dispatchEvent(toggleEvent('toggle', true));
    // As the browser does: the element with autofocus, the panel itself here.
    const first = panel.hasAttribute('autofocus') ? panel : panel.querySelector('[autofocus]');
    first?.focus({ preventScroll: true });
  };

  doc.addEventListener('click', (e) => {
    const button = e.target.closest?.('[popovertarget]');
    const panel = button && doc.getElementById(button.getAttribute('popovertarget'));
    if (!panel) return;
    const action = button.getAttribute('popovertargetaction') || 'toggle';
    if (action === 'hide' || (action === 'toggle' && isOpen(panel))) hide(panel);
    else show(panel, button);
  });

  // A touch outside, as for the browser: on iOS a click on what is not a link or a button does not reach the document.
  // The buttons of the panels are left to the click above, or a touch on the button of an open panel would close it
  // and its click open it again.
  doc.addEventListener('pointerdown', (e) => {
    if (e.target.closest?.('[popovertarget]')) return;
    for (const open of doc.querySelectorAll('.panel.is-open')) if (!open.contains(e.target)) hide(open);
  });

  doc.addEventListener('keydown', (e) => {
    if (e.key !== 'Escape') return;
    for (const open of doc.querySelectorAll('.panel.is-open')) hide(open);
  });
}

let emulated = false;

/** Binds every panel of the page. */
export function bindPanels(root = document) {
  if (!emulated && !hasPopover()) {
    emulated = true;
    emulatePopovers();
  }
  for (const panel of root.querySelectorAll('.panel[popover]')) bindPanel(panel);
}
