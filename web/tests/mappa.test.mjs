// Tests for the map: the numbers of its data attributes and the address of a searched area.
import test from 'node:test';
import assert from 'node:assert/strict';
import { areaAddress, readNumbers } from '../js/mappa.js';

const around = { west: 12.123456, south: 42.9, east: 12.7, north: 43.35 };

test('an area keeps the filters and leaves the text, the place, the radius and the chosen cinema', () => {
  assert.equal(
    areaAddress('?q=terni&catena=uci&oggi=1&ordina=film&raggio=50&vista=mappa&cinema=uci-perugia&area=1,2,3,4', around),
    '/cinema?catena=uci&oggi=1&ordina=film&vista=mappa&area=12.1235,42.9,12.7,43.35');
});

test('an area without filters has only the area, cut at the edges of the Earth', () => {
  assert.equal(areaAddress('', around), '/cinema?vista=mappa&area=12.1235,42.9,12.7,43.35');
  assert.equal(areaAddress('', { west: -400, south: -95, east: 400, north: 95 }), '/cinema?vista=mappa&area=-180,-90,180,90');
});

test('numbers are read only when they are all there', () => {
  assert.deepEqual(readNumbers('43.11,12.39', 2), [43.11, 12.39]);
  for (const text of ['', undefined, '43.11', '43.11,', '43.11,x', '1,2,3']) assert.equal(readNumbers(text, 2), null);
});
