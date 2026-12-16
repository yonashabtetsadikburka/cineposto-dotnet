// What the scripts still decide on the home: the states of the start times while the page stays open, the rotation of the
// hero and the posters. The rules of the home itself are drawn on the server and tested in tests/CinePosto.Web.Tests/Home.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { ticketStates, heroLead, minutesOf, splitTimes, rotates, soonMinutes, ROTATION_MS } from '../js/home.js';
import { isUpright } from '../js/poster.js';

const TODAY = '2026-11-28';
const TOMORROW = '2026-11-29';
// 14:37 in Rome, as in the mockup.
const NOW = { date: TODAY, minutes: minutesOf('14:37') };


test('a start time is past only today and only once it has gone by', () => {
  assert.deepEqual(ticketStates(['14:10', '14:37', '21:00'], TODAY, NOW), ['past', 'later', 'later']);
  assert.deepEqual(ticketStates(['00:10'], TOMORROW, NOW), ['later']);
  assert.deepEqual(ticketStates(['00:10'], '2026-09-22', NOW), ['later']);
});

test('a group that marks its next showing marks the first one that has not started, only today', () => {
  assert.deepEqual(ticketStates(['14:10', '15:20', '17:00'], TODAY, NOW, { markNext: true }), ['past', 'next', 'later']);
  assert.deepEqual(ticketStates(['14:10', '14:20'], TODAY, NOW, { markNext: true }), ['past', 'past']);
  assert.deepEqual(ticketStates(['15:20', '17:00'], TOMORROW, NOW, { markNext: true }), ['later', 'later']);
});

test('the hero counts down within two hours, names the time further away, and ends with the day', () => {
  assert.deepEqual(heroLead(['14:10', '15:20'], TODAY, NOW), { kind: 'countdown', minutes: 43, time: '15:20' });
  assert.deepEqual(heroLead(['14:37'], TODAY, NOW), { kind: 'countdown', minutes: 0, time: '14:37' });
  assert.deepEqual(heroLead(['16:38'], TODAY, NOW), { kind: 'nextAt', time: '16:38' });
  assert.deepEqual(heroLead(['16:37'], TODAY, NOW), { kind: 'countdown', minutes: 120, time: '16:37' });
  assert.deepEqual(heroLead(['15:10'], TOMORROW, NOW), { kind: 'firstAt', time: '15:10' });
  assert.deepEqual(heroLead(['09:00', '11:00'], TODAY, NOW), { kind: 'none' });
});

test('a row of a cinema lists the times that started today apart, and shows at most six places', () => {
  // As HomeModel.SplitTimes on the server: the script keeps the row right while the page stays open.
  assert.deepEqual(splitTimes(['14:10', '14:15', '18:00'], TODAY, NOW), { shown: [2], started: ['14:10', '14:15'], more: 0 });
  assert.deepEqual(splitTimes(['14:10', '18:00'], TOMORROW, NOW), { shown: [0, 1], started: [], more: 0 });
  const six = ['15:00', '16:00', '17:00', '18:00', '19:00', '20:00'];
  assert.deepEqual(splitTimes(six, TODAY, NOW), { shown: [0, 1, 2, 3, 4, 5], started: [], more: 0 });
  assert.deepEqual(splitTimes([...six, '21:00'], TODAY, NOW), { shown: [0, 1, 2, 3, 4], started: [], more: 2 });
  assert.deepEqual(splitTimes(['14:00', ...six], TODAY, NOW).more, 0);
});

test('a start after midnight carries its own day: it has started only on the day after', () => {
  // The page of the 28th at the end of its row: 00:30 of the 29th.
  const days = [TODAY, TODAY, TOMORROW];
  assert.deepEqual(splitTimes(['14:10', '18:00', '00:30'], days, NOW), { shown: [1, 2], started: ['14:10'], more: 0 });
  assert.deepEqual(ticketStates(['14:10', '18:00', '00:30'], days, NOW), ['past', 'later', 'later']);
  const afterMidnight = { date: TOMORROW, minutes: minutesOf('01:00') };
  assert.deepEqual(splitTimes(['18:00', '00:30'], [TODAY, TOMORROW], afterMidnight), { shown: [0], started: ['00:30'], more: 0 });
  // A group that marks its next showing still does, with one day per time.
  assert.deepEqual(ticketStates(['14:10', '15:20'], [TODAY, TODAY], NOW, { markNext: true }), ['past', 'next']);
});

test('the hero turns every 6 seconds, never with reduced motion, and stops when paused, hovered, focused or hidden', () => {
  const free = { reducedMotion: false, paused: false, hovered: false, focused: false, hidden: false };
  assert.equal(ROTATION_MS, 6000);
  assert.equal(rotates(free), true);
  for (const key of Object.keys(free)) assert.equal(rotates({ ...free, [key]: true }), false, key);
});

test('a card of "Tra poco" counts the minutes to its time and goes once it has started', () => {
  const now = { date: '2026-09-22', minutes: 14 * 60 + 37 };
  assert.equal(soonMinutes('15:20', now), 43);
  assert.equal(soonMinutes('14:37', now), 0);
  assert.equal(soonMinutes('14:36', now), null);
});

test('a poster fills its frame only when it is upright; any other shape becomes the placeholder', () => {
  assert.equal(isUpright(200, 300), true);
  assert.equal(isUpright(260, 300), true);
  assert.equal(isUpright(360, 530), true);
  assert.equal(isUpright(300, 300), false);
  assert.equal(isUpright(1024, 576), false);
  assert.equal(isUpright(0, 0), false);
});
