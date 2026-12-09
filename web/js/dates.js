// Date helpers. Dates travel as ISO strings (yyyy-MM-dd), exactly as the API sends them. "Today" and "now" are
// those of Rome, where the cinemas are (NFR-01), whatever the time zone of the device. Day and month names come
// from Intl, so no language-specific text is written here.
import { getLocale, t } from './i18n.js';

export const TIME_ZONE = 'Europe/Rome';
/** Today and the next seven days (NFR-02). */
export const WINDOW_DAYS = 8;

const DAY_MS = 24 * 60 * 60 * 1000;

const romeClock = new Intl.DateTimeFormat('en-GB', {
  timeZone: TIME_ZONE, year: 'numeric', month: '2-digit', day: '2-digit', hour: '2-digit', minute: '2-digit', hourCycle: 'h23',
});

/** The calendar day in Rome and the minutes since its midnight. */
export function romeNow(now = new Date()) {
  const part = Object.fromEntries(romeClock.formatToParts(now).map(({ type, value }) => [type, value]));
  return { date: `${part.year}-${part.month}-${part.day}`, minutes: Number(part.hour) * 60 + Number(part.minute) };
}

export function todayStr(now = new Date()) {
  return romeNow(now).date;
}

// Noon UTC keeps the calendar day the same in every time zone.
function parse(iso) {
  const [y, m, d] = iso.split('-').map(Number);
  return new Date(Date.UTC(y, m - 1, d, 12));
}

/** Today and the next days, as ISO strings. */
export function weekDates(now = new Date(), days = WINDOW_DAYS) {
  const first = parse(todayStr(now)).getTime();
  return Array.from({ length: days }, (_, i) => new Date(first + i * DAY_MS).toISOString().slice(0, 10));
}

const format = (iso, locale, options) => new Intl.DateTimeFormat(locale, { ...options, timeZone: 'UTC' }).format(parse(iso));

/** The short weekday with a capital, such as "Dom", and the day of the month. */
export function dayParts(iso, locale = getLocale()) {
  const weekday = format(iso, locale, { weekday: 'short' }).replace(/\.$/, '');
  return { weekday: weekday.charAt(0).toLocaleUpperCase(locale) + weekday.slice(1), day: parse(iso).getUTCDate() };
}

/** Weekday, day and month in words, such as "domenica 29 novembre". */
export function longDate(iso, locale = getLocale()) {
  return format(iso, locale, { weekday: 'long', day: 'numeric', month: 'long' }).replace(',', '');
}

/** Short weekday plus day number, such as "MAR 22". Three-letter weekdays stay distinct (MAR is not MER). */
export function dayLabel(iso, locale = getLocale()) {
  const { weekday, day } = dayParts(iso, locale);
  return `${weekday.toUpperCase()} ${day}`;
}

/** Day and short month, such as "22 set". */
export function dayMonth(iso, locale = getLocale()) {
  return format(iso, locale, { day: 'numeric', month: 'short' });
}

/** Numeric date with the order of the locale, such as "22/09/2026". */
export function fullDate(iso, locale = getLocale()) {
  return format(iso, locale, { day: '2-digit', month: '2-digit', year: 'numeric' });
}

export function pillLabel(iso, index) {
  return index === 0 ? t('date.today') : dayLabel(iso);
}

/**
 * Chooses the day to open on: today if it has showings, otherwise the next day that has some, otherwise the
 * most recent one. A result in the past means the data is out of date.
 */
export function pickDefaultDate(dates, today) {
  if (!dates.length || dates.includes(today)) return today;
  return dates.find((d) => d > today) ?? dates[dates.length - 1];
}

// The day chosen by the user, shared between the Home and Films pages. Each page is a new document, so the day is
// also kept in the session storage of the tab; without it (Node, private modes) it lasts as long as the page.
const SELECTED_KEY = 'cineposto-day';
let selected = null;

export function getSelectedDate() {
  if (selected) return selected;
  try {
    const stored = globalThis.sessionStorage?.getItem(SELECTED_KEY);
    if (/^\d{4}-\d{2}-\d{2}$/.test(stored ?? '')) selected = stored;
  } catch { /* storage is optional */ }
  return selected;
}

export function setSelectedDate(iso) {
  selected = iso;
  try { globalThis.sessionStorage?.setItem(SELECTED_KEY, iso); } catch { /* storage is optional */ }
}
