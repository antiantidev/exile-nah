import test from 'node:test';
import assert from 'node:assert/strict';
import { translate, translateError } from '../src/i18n.js';

test('Vietnamese covers the main settings, progress and errors', () => {
  for (const text of ['Settings', 'Game file', 'Language', 'Color Mods', 'Monster Icons', 'Apply changes', 'Restore backup', 'Finding files', 'Writing files', 'Select valid patches.']) {
    assert.notEqual(translate('vi', text), text, `${text} is untranslated`);
    assert.equal(translate('en', text), text);
  }
});

test('unknown game content and errors remain readable', () => {
  assert.equal(translate('vi', 'Black Morrigan'), 'Black Morrigan');
  assert.equal(translateError('vi', 'Unexpected disk failure'), 'Unexpected disk failure');
  assert.notEqual(translateError('vi', 'Select valid patches.'), 'Select valid patches.');
});
