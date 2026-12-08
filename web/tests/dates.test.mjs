import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { loadLanguage } from '../js/i18n.js';
import {
  romeNow, todayStr, weekDates, dayParts, longDate, dayLabel, dayMonth, fullDate, pillLabel, pickDefaultDate,
  getSelectedDate, setSelectedDate,
} from '../js/dates.js';

const messages = (language) => JSON.parse(readFileSync(new URL(`../i18n/${language}.json`, import.meta.url), 'utf8'));
const loader = async (language) => messages(language);

// The instants are given in UTC, so the results do not depend on the time zone of the machine.
const at = (instant) => new Date(instant);

test('the day and the time are those of Rome, in winter and in summer', () => {
  assert.deepEqual(romeNow(at('2026-11-28T13:37:00Z')), { date: '2026-11-28', minutes: 14 * 60 + 37 });
  assert.deepEqual(romeNow(at('2026-07-01T13:37:00Z')), { date: '2026-07-01', minutes: 15 * 60 + 37 });
});

test('after midnight in Rome it is already the next day, and midnight is minute zero', () => {
  assert.equal(todayStr(at('2026-11-25T23:30:00Z')), '2026-11-26');
  assert.equal(romeNow(at('2026-11-25T23:00:00Z')).minutes, 0);
});

test('weekDates returns the eight days from today in Rome, across a month and a year end', () => {
  assert.deepEqual(weekDates(at('2026-11-28T12:00:00Z')), [
    '2026-11-28', '2026-11-29', '2026-11-30', '2026-12-01', '2026-12-02', '2026-12-03', '2026-12-04', '2026-12-05',
  ]);
  assert.deepEqual(weekDates(at('2026-12-30T23:30:00Z'), 3), ['2026-12-31', '2027-01-01', '2027-01-02']);
});

test('the day clocks change in Europe does not skip or repeat a day', () => {
  assert.deepEqual(weekDates(at('2027-03-27T22:30:00Z'), 3), ['2027-03-27', '2027-03-28', '2027-03-29']);
  assert.deepEqual(weekDates(at('2026-10-24T22:30:00Z'), 3), ['2026-10-25', '2026-10-26', '2026-10-27']);
});

test('dayParts and longDate write the day in the chosen language', () => {
  assert.deepEqual(dayParts('2026-11-29', 'it-IT'), { weekday: 'Dom', day: 29 });
  assert.equal(longDate('2026-11-29', 'it-IT'), 'domenica 29 novembre');
  assert.equal(longDate('2026-12-01', 'en-GB'), 'Tuesday 1 December');
});

test('dayLabel gives a three-letter weekday and the day, in the chosen language', () => {
  // 2026-09-22 is a Tuesday and 2026-09-23 a Wednesday.
  assert.equal(dayLabel('2026-09-22', 'it-IT'), 'MAR 22');
  assert.equal(dayLabel('2026-09-23', 'it-IT'), 'MER 23');
  assert.match(dayLabel('2026-09-22', 'en-GB'), /^TUE 22$/);
  assert.notEqual(dayLabel('2026-09-22', 'it-IT').split(' ')[0], dayLabel('2026-09-23', 'it-IT').split(' ')[0]);
});

test('dayMonth and fullDate follow the locale and do not shift with the time zone', () => {
  assert.match(dayMonth('2026-09-22', 'it-IT'), /^22 set/i);
  assert.match(dayMonth('2026-09-22', 'en-GB'), /^22 Sep/);
  assert.equal(fullDate('2026-09-22', 'it-IT'), '22/09/2026');
  assert.equal(fullDate('2026-01-01', 'en-GB'), '01/01/2026');
});

test('pillLabel says "today" for the first day and a weekday for the others', async () => {
  await loadLanguage('it', loader);
  assert.equal(pillLabel('2026-09-22', 0), 'Oggi');
  assert.match(pillLabel('2026-09-23', 1), /^MER 23$/);
  await loadLanguage('en', loader);
  assert.equal(pillLabel('2026-09-22', 0), 'Today');
  await loadLanguage('it', loader);
});

test('pickDefaultDate: today when it has showings', () => {
  assert.equal(pickDefaultDate(['2026-11-24', '2026-11-25', '2026-11-27'], '2026-11-25'), '2026-11-25');
});

test('pickDefaultDate: the next day with showings when today has none', () => {
  assert.equal(pickDefaultDate(['2026-11-20', '2026-11-27', '2026-11-28'], '2026-11-25'), '2026-11-27');
});

test('pickDefaultDate: the latest past day when there is nothing ahead (the data is out of date)', () => {
  assert.equal(pickDefaultDate(['2026-09-22', '2026-09-25'], '2026-11-25'), '2026-09-25');
});

test('pickDefaultDate: with no data at all it stays on today', () => {
  assert.equal(pickDefaultDate([], '2026-11-25'), '2026-11-25');
});

test('the selected day is shared and starts unset', () => {
  assert.equal(getSelectedDate(), null);
  setSelectedDate('2026-09-22');
  assert.equal(getSelectedDate(), '2026-09-22');
  setSelectedDate(null);
});
