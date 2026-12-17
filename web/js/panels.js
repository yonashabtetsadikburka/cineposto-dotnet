// The panels that open from a button. Opening, Esc, a click outside and the top layer are those of the native popover,
// so a panel works without this module; here it is placed next to its button and the button says if it is open.
// On phones a panel is a sheet at the bottom of the screen, and the styles place it.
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

/** Binds every panel of the page. */
export function bindPanels(root = document) {
  for (const panel of root.querySelectorAll('.panel[popover]')) bindPanel(panel);
}
