import assert from 'node:assert/strict';
import test from 'node:test';
import { initializeSentry } from './SentryTelemetryInit';

const sampleDsn = 'https://public@sentry.example/1';

test('initializeSentry is a no-op without a DSN', () => {
  let initialized = false;
  const started = initializeSentry({
    sentry: { init: () => { initialized = true; } },
    env: { NODE_ENV: 'production' },
  });

  assert.equal(started, false);
  assert.equal(initialized, false);
});

test('initializeSentry inits the SDK when EXPO_PUBLIC_SENTRY_DSN is set', () => {
  let options: Record<string, unknown> | undefined;
  const started = initializeSentry({
    sentry: {
      init: (value) => { options = value; },
      browserReplayIntegration: () => ({ name: 'Replay' }),
      mobileReplayIntegration: () => ({ name: 'MobileReplay' }),
    },
    env: {
      EXPO_PUBLIC_SENTRY_DSN: sampleDsn,
      NODE_ENV: 'production',
    },
    appVersion: '1.2.3',
    platform: 'web',
  });

  assert.equal(started, true);
  assert.equal(options?.dsn, sampleDsn);
  assert.equal(options?.tracesSampleRate, 0);
  assert.equal(options?.sendDefaultPii, false);
  assert.equal(options?.replaysSessionSampleRate, 0.1);
  assert.equal(options?.replaysOnErrorSampleRate, 1.0);
  assert.deepEqual(options?.integrations, [{ name: 'Replay' }, { name: 'MobileReplay' }]);
});

test('initializeSentry does not throw when the SDK init fails', () => {
  const started = initializeSentry({
    sentry: {
      init: () => {
        throw new Error('native unavailable');
      },
    },
    env: {
      EXPO_PUBLIC_SENTRY_DSN: sampleDsn,
      NODE_ENV: 'production',
    },
    appVersion: '1.2.3',
    platform: 'ios',
  });

  assert.equal(started, false);
});
