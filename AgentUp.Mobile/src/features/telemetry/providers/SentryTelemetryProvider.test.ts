import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import {
  browserReplayPrivacy,
  component,
  mobileReplayPrivacy,
  readProcessRequest,
  replaysOnErrorSampleRate,
  replaysSessionSampleRate,
  scrubSensitiveHeaders,
  sentryInitOptions,
  sentryReplayIntegrations,
  sentryTags,
  tryCreateSentryTelemetry,
} from './SentryTelemetryProvider';

const sampleDsn = 'https://public@sentry.example/1';

test('tryCreateSentryTelemetry returns null when the DSN is missing', () => {
  assert.equal(tryCreateSentryTelemetry({ dsn: null }), null);
  assert.equal(tryCreateSentryTelemetry({ dsn: '  ' }), null);
});

test('tryCreateSentryTelemetry uses packaged production contract for production builds', () => {
  const settings = tryCreateSentryTelemetry({
    dsn: ` ${sampleDsn} `,
    nodeEnv: 'production',
    appVersion: '1.2.3',
    platform: 'web',
  });

  assert.deepEqual(settings, {
    dsn: sampleDsn,
    component,
    deployment: 'packaged',
    environment: 'production',
    release: '1.2.3',
    rid: 'web',
  });
});

test('tryCreateSentryTelemetry uses development contract outside production', () => {
  const settings = tryCreateSentryTelemetry({
    dsn: sampleDsn,
    nodeEnv: 'development',
    appVersion: '1.2.3',
  });

  assert.equal(settings?.deployment, 'development');
  assert.equal(settings?.environment, 'development');
  assert.equal(settings?.rid, null);
});

test('tryCreateSentryTelemetry honors release and environment overrides', () => {
  const settings = tryCreateSentryTelemetry({
    dsn: sampleDsn,
    nodeEnv: 'development',
    sentryEnvironment: 'production',
    sentryRelease: '9.9.9',
    appVersion: '1.2.3',
  });

  assert.equal(settings?.environment, 'production');
  assert.equal(settings?.release, '9.9.9');
});

test('sentryInitOptions keeps traces off and session replay sampled', () => {
  const settings = tryCreateSentryTelemetry({
    dsn: sampleDsn,
    nodeEnv: 'production',
    appVersion: '1.2.3',
    platform: 'web',
  });
  assert.ok(settings);

  assert.deepEqual(sentryInitOptions(settings), {
    dsn: sampleDsn,
    release: '1.2.3',
    environment: 'production',
    sendDefaultPii: false,
    tracesSampleRate: 0,
    enableAutoSessionTracking: false,
    replaysSessionSampleRate,
    replaysOnErrorSampleRate,
    initialScope: {
      tags: sentryTags(settings),
    },
  });
  assert.deepEqual(sentryTags(settings), {
    'agentup.component': 'mobile',
    'agentup.deployment': 'packaged',
    'agentup.rid': 'web',
  });
});

test('scrubSensitiveHeaders removes authorization and cookie headers', () => {
  const event = {
    request: {
      headers: {
        Authorization: 'Bearer secret',
        Cookie: 'session=abc',
        'Set-Cookie': 'session=abc',
        'Content-Type': 'application/json',
      },
      cookies: 'session=abc',
    },
  };

  const scrubbed = scrubSensitiveHeaders(event);

  assert.equal(scrubbed, event);
  assert.deepEqual(event.request.headers, { 'Content-Type': 'application/json' });
  assert.equal(event.request.cookies, null);
});

test('readProcessRequest uses static Expo public env access so Metro inlines the DSN', () => {
  const source = readFileSync(new URL('./SentryTelemetryProvider.ts', import.meta.url), 'utf8');
  assert.match(source, /process\.env\.EXPO_PUBLIC_SENTRY_DSN/);
  assert.match(source, /process\.env\.EXPO_PUBLIC_SENTRY_RELEASE/);
  assert.match(source, /process\.env\.EXPO_PUBLIC_SENTRY_ENVIRONMENT/);
});

test('sentryReplayIntegrations wires masked browser and mobile replay', () => {
  const browserCalls: unknown[] = [];
  const mobileCalls: unknown[] = [];
  const integrations = sentryReplayIntegrations({
    browserReplayIntegration: (options) => {
      browserCalls.push(options);
      return { name: 'Replay' };
    },
    mobileReplayIntegration: (options) => {
      mobileCalls.push(options);
      return { name: 'MobileReplay' };
    },
  });

  assert.deepEqual(browserCalls, [browserReplayPrivacy]);
  assert.deepEqual(mobileCalls, [mobileReplayPrivacy]);
  assert.deepEqual(integrations, [{ name: 'Replay' }, { name: 'MobileReplay' }]);
});

test('sentryReplayIntegrations keeps crash reporting when a replay factory throws', () => {
  const integrations = sentryReplayIntegrations({
    browserReplayIntegration: () => {
      throw new Error('web replay unavailable');
    },
    mobileReplayIntegration: () => ({ name: 'MobileReplay' }),
  });

  assert.deepEqual(integrations, [{ name: 'MobileReplay' }]);
});

test('readProcessRequest maps Expo public Sentry variables', () => {
  const request = readProcessRequest({
    EXPO_PUBLIC_SENTRY_DSN: sampleDsn,
    EXPO_PUBLIC_SENTRY_ENVIRONMENT: 'production',
    EXPO_PUBLIC_SENTRY_RELEASE: '9.9.9',
    NODE_ENV: 'production',
  }, '1.2.3', 'web');

  assert.deepEqual(request, {
    dsn: sampleDsn,
    nodeEnv: 'production',
    sentryEnvironment: 'production',
    sentryRelease: '9.9.9',
    appVersion: '1.2.3',
    platform: 'web',
  });
});
