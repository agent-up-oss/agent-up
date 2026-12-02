import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const metroConfig = readFileSync(
  join(dirname(fileURLToPath(import.meta.url)), '..', 'metro.config.js'),
  'utf8',
);

test('Metro keeps the singleton resolver and does not wrap with Sentry debug ids', () => {
  assert.match(metroConfig, /const SINGLETONS = new Set\(/);
  assert.match(metroConfig, /originModulePath: appEntry/);
  assert.match(metroConfig, /module\.exports = config;/);
  assert.equal(/require\(['"]@sentry\/react-native\/metro['"]\)/.test(metroConfig), false);
});
