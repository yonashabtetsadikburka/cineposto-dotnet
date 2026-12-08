// The city chosen in the header or with the chips of the home. One value, kept while the page is open; an
// empty string means the whole region.

let city = '';
const listeners = new Set();

export function getCity() {
  return city;
}

export function setCity(value) {
  if (value === city) return;
  city = value;
  for (const listener of listeners) listener(city);
}

/** Calls `listener` at every change. Returns the function that stops it. */
export function onCityChange(listener) {
  listeners.add(listener);
  return () => listeners.delete(listener);
}
