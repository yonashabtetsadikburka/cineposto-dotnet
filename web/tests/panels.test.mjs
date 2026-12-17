import { test } from 'node:test';
import assert from 'node:assert/strict';
import { panelPlace } from '../js/panels.js';

const desktop = { width: 1440, height: 900 };

test('a panel opens under its button, from its left side', () => {
  assert.deepEqual(panelPlace({ left: 200, bottom: 100 }, 380, desktop), { left: 200, top: 108, maxHeight: 776 });
});

test('a panel stays inside the screen', () => {
  // Too far right: it moves left. Too far left: it keeps the margin.
  assert.equal(panelPlace({ left: 1300, bottom: 60 }, 380, desktop).left, 1440 - 380 - 16);
  assert.equal(panelPlace({ left: -40, bottom: 60 }, 380, desktop).left, 16);
  // A button near the bottom: the panel moves up, so there is room for something to read.
  const low = panelPlace({ left: 200, bottom: 880 }, 380, desktop);
  assert.equal(low.top, 900 - 240 - 16);
  assert.equal(low.maxHeight, 240);
});

test('a button scrolled out of the top leaves the panel on the screen', () => {
  assert.equal(panelPlace({ left: 200, bottom: -300 }, 380, desktop).top, 16);
});
