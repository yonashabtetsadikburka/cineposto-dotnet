// The smallest target for a finger is 44px: no rule of the styles may ask for a smaller minimum height.
import test from 'node:test';
import assert from 'node:assert/strict';
import { readdirSync, readFileSync } from 'node:fs';

const cssDir = new URL('../css/', import.meta.url);

test('no rule sets a minimum height under 44px', () => {
  const small = [];
  for (const file of readdirSync(cssDir).filter((f) => f.endsWith('.css'))) {
    const css = readFileSync(new URL(file, cssDir), 'utf8');
    for (const match of css.matchAll(/min-height:\s*(\d+(?:\.\d+)?)px/g)) {
      if (Number(match[1]) < 44) small.push(`${file}: ${match[0]}`);
    }
  }
  assert.deepEqual(small, []);
});
