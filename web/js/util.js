// Small helpers shared by the scripts: HTML escaping, the scrolling of the visitor's choice and the inline SVG icons.

export function esc(value) {
  return String(value ?? '').replace(/[&<>"']/g, (c) => ({
    '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;',
  }[c]));
}

/** Scrolling is smooth unless the user asks for less motion. */
export function scrollBehavior() {
  return globalThis.matchMedia?.('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth';
}

function svg(path) {
  return `<svg class="icon" fill="none" stroke="currentColor" viewBox="0 0 24 24" aria-hidden="true"><path stroke-linecap="round" stroke-linejoin="round" stroke-width="2" d="${path}"/></svg>`;
}

export const ICONS = {
  x: svg('M6 18L18 6M6 6l12 12'),
};
