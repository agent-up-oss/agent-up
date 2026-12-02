import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import test from 'node:test';

const require = createRequire(import.meta.url);
const {
  hasSentryAuthToken,
  sentryExpoPluginOptions,
  sentryOrganization,
  sentryProjects,
  sentryReleaseName,
  sentryUrl,
  sourceMapUploadArgs,
  webSentryRelease,
} = require('./sentry-properties.js');

test('sentry identity is the EU agent-up-oss org and per-deployment projects', () => {
  assert.equal(sentryOrganization, 'agent-up-oss');
  assert.equal(sentryUrl, 'https://de.sentry.io/');
  assert.deepEqual(sentryProjects, {
    ios: 'agent-up-mobile-ios',
    android: 'agent-up-mobile-android',
    web: 'agent-up-mobile-web',
  });
});

test('hasSentryAuthToken is only true when the organization token is set', () => {
  assert.equal(hasSentryAuthToken({}), false);
  assert.equal(hasSentryAuthToken({ SENTRY_AUTH_TOKEN: '   ' }), false);
  assert.equal(hasSentryAuthToken({ SENTRY_AUTH_TOKEN: 'sntrys_example' }), true);
});

test('sentryReleaseName joins marketing version and store build number', () => {
  assert.equal(sentryReleaseName('0.0.0', '42'), '0.0.0+42');
  assert.equal(sentryReleaseName('2.3.4', '99'), '2.3.4+99');
  assert.equal(sentryReleaseName('2.3.4', ''), '2.3.4');
});

test('webSentryRelease prefers the public release, then Sentry, then the Pages commit', () => {
  assert.equal(webSentryRelease({ EXPO_PUBLIC_SENTRY_RELEASE: '1.2.3+4' }), '1.2.3+4');
  assert.equal(webSentryRelease({ SENTRY_RELEASE: 'from-sentry', CF_PAGES_COMMIT_SHA: 'abc' }), 'from-sentry');
  assert.equal(webSentryRelease({ CF_PAGES_COMMIT_SHA: 'abc123' }), 'abc123');
  assert.equal(webSentryRelease({}), '');
});

test('sentryExpoPluginOptions enables native upload only when the token is present', () => {
  assert.deepEqual(sentryExpoPluginOptions({}), {
    organization: sentryOrganization,
    url: sentryUrl,
    disableAutoUpload: true,
  });
  assert.deepEqual(
    sentryExpoPluginOptions({
      SENTRY_AUTH_TOKEN: 'sntrys_example',
      SENTRY_PROJECT: sentryProjects.ios,
    }),
    {
      organization: sentryOrganization,
      url: sentryUrl,
      project: sentryProjects.ios,
      disableAutoUpload: false,
    },
  );
  assert.equal(
    Object.hasOwn(sentryExpoPluginOptions({ SENTRY_AUTH_TOKEN: 'sntrys_example' }), 'authToken'),
    false,
  );
});

test('sourceMapUploadArgs target the web project and optional release', () => {
  assert.deepEqual(sourceMapUploadArgs({}, 'dist'), [
    'sourcemaps',
    'upload',
    '--org',
    sentryOrganization,
    '--project',
    sentryProjects.web,
    '--url',
    'https://de.sentry.io',
    'dist',
  ]);
  assert.deepEqual(sourceMapUploadArgs({ EXPO_PUBLIC_SENTRY_RELEASE: '1.2.3+4' }, 'out'), [
    'sourcemaps',
    'upload',
    '--org',
    sentryOrganization,
    '--project',
    sentryProjects.web,
    '--url',
    'https://de.sentry.io',
    '--release',
    '1.2.3+4',
    'out',
  ]);
});
