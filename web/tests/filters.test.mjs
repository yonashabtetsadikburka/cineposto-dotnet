import { test } from 'node:test';
import assert from 'node:assert/strict';
import { choicesAddress, fold, hasWords } from '../js/filters.js';

test('a cinema is found by any part of its name or city, without accents and capital letters', () => {
  const row = 'Cinema Méliès Perugia, a 2,1 km';
  assert.equal(fold('Città'), 'citta');
  assert.ok(hasWords(row, 'melies'));
  assert.ok(hasWords(row, '  PERUGIA  cine '));
  assert.ok(hasWords(row, ''));
  assert.ok(!hasWords(row, 'melies terni'));
});

test('the address of the choices has every value, without the empty ones and the anchor', () => {
  assert.equal(
    choicesAddress('/#in-sala', [['fascia', ''], ['genere', 'Azione'], ['genere', 'Commedia'], ['lingua', 'VO']]),
    '/?genere=Azione&genere=Commedia&lingua=VO');
  assert.equal(choicesAddress('/film', [['ordina', '']]), '/film');
});
