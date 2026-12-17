// The panel "Filtri" of every page (src/CinePosto.Web/Pages/Shared/_Filters.cshtml). It is a form that works without
// this module, which adds three things: the last button says how many results the choices have, "Azzera" clears them
// without leaving the panel, and a long list of cinemas can be searched.
import { t } from './i18n.js';

const COUNT_DELAY_MS = 200;
const SIDE_CHOICE_KEY = 'cp-side-choice';

/** Lower case, without accents: "Citt\u00e0" and "citta" are the same. */
export function fold(text) {
  return text.normalize('NFD').replace(/\p{M}/gu, '').toLowerCase();
}

/** True when every word of the search is somewhere in the text. */
export function hasWords(text, search) {
  const folded = fold(text);
  return fold(search).split(/\s+/).every((word) => folded.includes(word));
}

/** The address of a form with its choices: the empty ones ("all", the default order) say nothing and stay out. */
export function choicesAddress(action, entries) {
  const query = new URLSearchParams([...entries].filter(([, value]) => value !== ''));
  const path = action.split('#')[0];
  return query.size ? `${path}?${query}` : path;
}

function bindCount(form) {
  const apply = form.querySelector('[data-filters-apply]');
  const status = form.querySelector('[data-filters-status]');
  let timer = null;
  let request = null;

  async function count() {
    request?.abort();
    const mine = new AbortController();
    request = mine;
    let text;
    try {
      // The server draws the page of these choices: its own button has the count, in the language of the page.
      const response = await fetch(choicesAddress(form.getAttribute('action'), new FormData(form)), { signal: mine.signal });
      if (!response.ok) throw new Error(`The filters answered ${response.status}`);
      const page = new DOMParser().parseFromString(await response.text(), 'text/html');
      text = page.querySelector('[data-filters-apply]').textContent;
    } catch {
      if (mine.signal.aborted) return;
      // An old count would be wrong: the button still applies the choices.
      text = t('filters.showResults');
    }
    if (mine.signal.aborted) return;
    apply.textContent = text;
    status.textContent = text;
  }

  return () => {
    clearTimeout(timer);
    request?.abort();
    timer = setTimeout(count, COUNT_DELAY_MS);
  };
}

function bindSearch(box) {
  const field = box.querySelector('.search-field');
  const input = field.querySelector('input');
  const none = box.querySelector('.choice-none');
  field.hidden = false;
  // Enter would send the form.
  input.addEventListener('keydown', (e) => { if (e.key === 'Enter') e.preventDefault(); });
  input.addEventListener('input', () => {
    let found = 0;
    for (const part of box.querySelectorAll('.choice-section')) {
      let shown = 0;
      for (const row of part.querySelectorAll('.choice-row')) {
        row.hidden = !hasWords(row.textContent, input.value);
        if (!row.hidden) shown += 1;
      }
      part.hidden = shown === 0;
      found += shown;
    }
    none.textContent = found ? '' : t('cinemas.noneFound');
  });
}

/**
 * The side column of the cinemas (from 960px): each choice opens the list again, so a visitor who uses the keyboard
 * would start from the top of the page. The choice gets its focus back, once.
 */
export function bindSideFilters() {
  const side = document.querySelector('[data-side-filters]');
  if (!side) return;
  try {
    const last = sessionStorage.getItem(SIDE_CHOICE_KEY);
    sessionStorage.removeItem(SIDE_CHOICE_KEY);
    if (last) document.getElementById(last)?.focus({ preventScroll: true });
    side.addEventListener('click', (e) => {
      const button = e.target.closest('button');
      // A click of the keyboard has no count of clicks.
      if (button && e.detail === 0) sessionStorage.setItem(SIDE_CHOICE_KEY, button.id);
    });
  } catch {
    // Without a storage the page works all the same.
  }
}

/** Binds the filters in the given part of the page. */
export function bindFilters(root = document) {
  for (const form of root.querySelectorAll('[data-filters] form')) {
    const changed = bindCount(form);
    form.addEventListener('change', (e) => { if (e.target.name) changed(); });
    form.addEventListener('formdata', (e) => {
      const entries = [...e.formData.entries()];
      for (const [name, value] of entries) if (value === '') e.formData.delete(name);
    });
    form.querySelector('[data-filters-reset]').addEventListener('click', (e) => {
      if (e.ctrlKey || e.metaKey || e.shiftKey) return; // a new tab still opens the page without filters
      e.preventDefault();
      for (const input of form.querySelectorAll('input[type="checkbox"], input[type="radio"]')) {
        input.checked = input.type === 'radio' && input.value === '';
      }
      changed();
    });
    for (const box of form.querySelectorAll('[data-choice-search]')) bindSearch(box);
  }
}
