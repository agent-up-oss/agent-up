import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const metroConfig = readFileSync(
  join(dirname(fileURLToPath(import.meta.url)), '..', 'metro.config.js'),
  'utf8',
);

test('Metro wraps the Expo config with Sentry debug ids after the singleton resolver', () => {
  assert.match(metroConfig, /require\('@sentry\/react-native\/metro'\)/);
  assert.match(metroConfig, /withSentryConfig/);
  assert.match(metroConfig, /const SINGLETONS = new Set\(/);
  assert.match(metroConfig, /originModulePath: appEntry/);
  assert.match(metroConfig, /module\.exports = withSentryConfig\(config\);/);
});
