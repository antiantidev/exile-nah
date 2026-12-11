import test from 'node:test';
import assert from 'node:assert/strict';
import { resetGameSettings } from '../src/settings.js';

test('reset clears only the selected game patch configuration', () => {
  const original = { PoE1: { path: 'first.ggpk', selected: ['camera'], settings: { camera: { zoom: 1.8 } } }, PoE2: { path: 'second.ggpk', selected: ['shadow'], settings: { shadow: {} } } };
  const result = resetGameSettings(original, 'PoE1');
  assert.deepEqual(result.PoE1, { path: 'first.ggpk', selected: [], settings: {} });
  assert.deepEqual(result.PoE2, original.PoE2);
  assert.deepEqual(original.PoE1.selected, ['camera']);
});

test('reset works when the game has no saved settings', () => {
  assert.deepEqual(resetGameSettings({}, 'PoE2'), { PoE2: { selected: [], settings: {} } });
});
