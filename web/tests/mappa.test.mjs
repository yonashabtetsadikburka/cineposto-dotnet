// Tests for the map: the numbers of its data attributes and the address of a searched area.
import test from 'node:test';
import assert from 'node:assert/strict';
import { areaAddress, pinHtml, readNumbers } from '../js/mappa.js';

const around = { west: 12.123456, south: 42.9, east: 12.7, north: 43.35 };

test('an area keeps the filters, with every chain, and leaves the place, the radius and the chosen cinema', () => {
  assert.equal(
    areaAddress('?catena=uci&catena=the-space&oggi=1&ordina=film&raggio=50&vista=mappa&cinema=uci-perugia&area=1,2,3,4', around),
    '/cinema?catena=uci&catena=the-space&oggi=1&ordina=film&vista=mappa&area=12.1235,42.9,12.7,43.35');
});

test('an area without filters has only the area, cut at the edges of the Earth', () => {
  assert.equal(areaAddress('', around), '/cinema?vista=mappa&area=12.1235,42.9,12.7,43.35');
  assert.equal(areaAddress('', { west: -400, south: -95, east: 400, north: 95 }), '/cinema?vista=mappa&area=-180,-90,180,90');
});

test('numbers are read only when they are all there', () => {
  assert.deepEqual(readNumbers('43.11,12.39', 2), [43.11, 12.39]);
  for (const text of ['', undefined, '43.11', '43.11,', '43.11,x', '1,2,3']) assert.equal(readNumbers(text, 2), null);
});

test('a pin shows the logo of its chain, else the initials, in a round with a tail', () => {
  assert.equal(
    pinHtml({ chain: 'uci', logo: '/assets/uci.png', monogram: '' }),
    '<span class="map-pin-body" aria-hidden="true"><span class="map-pin-disc chain-uci"><img src="/assets/uci.png" alt="" width="44" height="44" /></span><span class="map-pin-tail"></span></span>');
  assert.equal(
    pinHtml({ chain: 'independent', logo: undefined, monogram: 'PM' }),
    '<span class="map-pin-body" aria-hidden="true"><span class="map-pin-disc chain-independent">PM</span><span class="map-pin-tail"></span></span>');
});

test('a cinema logo keeps the ground it was drawn for, and nothing else becomes a class', () => {
  assert.equal(
    pinHtml({ chain: 'independent', logo: '/assets/cinemas/cinema-zenith.png', plate: 'dark', monogram: '' }),
    '<span class="map-pin-body" aria-hidden="true"><span class="map-pin-disc chain-independent"><img src="/assets/cinemas/cinema-zenith.png" alt="" class="logo-on-dark" width="44" height="44" /></span><span class="map-pin-tail"></span></span>');
  assert.match(pinHtml({ logo: '/a.png', plate: 'light' }), /class="logo-on-light"/);
  assert.doesNotMatch(pinHtml({ logo: '/a.png', plate: '" onload="x' }), /onload|logo-on-/);
});

test('only the large chains get their color, and the text of a pin is escaped', () => {
  assert.match(pinHtml({ chain: 'cinegatti', monogram: 'M' }), /chain-independent/);
  assert.match(pinHtml({ chain: undefined, monogram: 'A<B' }), />A&lt;B</);
});
