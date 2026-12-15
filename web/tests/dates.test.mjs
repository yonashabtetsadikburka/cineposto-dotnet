// The day and the time of Rome, which the scripts compare the start times with.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { romeNow } from '../js/dates.js';

// The instants are given in UTC, so the results do not depend on the time zone of the machine.
const at = (instant) => new Date(instant);

test('the day and the time are those of Rome, in winter and in summer', () => {
  assert.deepEqual(romeNow(at('2026-11-28T13:37:00Z')), { date: '2026-11-28', minutes: 14 * 60 + 37 });
  assert.deepEqual(romeNow(at('2026-07-01T13:37:00Z')), { date: '2026-07-01', minutes: 15 * 60 + 37 });
});

test('after midnight in Rome it is already the next day, and midnight is minute zero', () => {
  assert.equal(romeNow(at('2026-11-25T23:30:00Z')).date, '2026-11-26');
  assert.equal(romeNow(at('2026-11-25T23:00:00Z')).minutes, 0);
});

test('the day the clocks change in Europe keeps the right day and time', () => {
  assert.deepEqual(romeNow(at('2027-03-28T01:30:00Z')), { date: '2027-03-28', minutes: 3 * 60 + 30 });
  assert.deepEqual(romeNow(at('2026-10-25T01:30:00Z')), { date: '2026-10-25', minutes: 2 * 60 + 30 });
});
