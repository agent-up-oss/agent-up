'use strict';

const sentryOrganization = 'agent-up-oss';
const sentryUrl = 'https://de.sentry.io/';
const sentryProjects = {
  ios: 'agent-up-mobile-ios',
  android: 'agent-up-mobile-android',
  web: 'agent-up-mobile-web',
};

function hasSentryAuthToken(env = {}) {
  return String(env.SENTRY_AUTH_TOKEN || '').trim().length > 0;
}

function sentryReleaseName(version, versionCode) {
  const releaseVersion = String(version || '').trim();
  const releaseCode = String(versionCode || '').trim();
  if (releaseVersion && releaseCode) {
    return `${releaseVersion}+${releaseCode}`;
  }

  return releaseVersion;
}

function webSentryRelease(env = {}) {
  return String(
    env.EXPO_PUBLIC_SENTRY_RELEASE || env.SENTRY_RELEASE || env.CF_PAGES_COMMIT_SHA || '',
  ).trim();
}

function sentryExpoPluginOptions(env = {}) {
  const project = String(env.SENTRY_PROJECT || '').trim();
  return {
    organization: sentryOrganization,
    url: sentryUrl,
    ...(project ? { project } : {}),
    disableAutoUpload: !hasSentryAuthToken(env),
  };
}

function sourceMapUploadArgs(env = {}, distDirectory = 'dist') {
  const args = [
    'sourcemaps',
    'upload',
    '--org',
    sentryOrganization,
    '--project',
    sentryProjects.web,
    '--url',
    sentryUrl.replace(/\/$/, ''),
  ];
  const release = webSentryRelease(env);
  if (release) {
    args.push('--release', release);
  }

  args.push(distDirectory);
  return args;
}

module.exports = {
  hasSentryAuthToken,
  sentryExpoPluginOptions,
  sentryOrganization,
  sentryProjects,
  sentryReleaseName,
  sentryUrl,
  sourceMapUploadArgs,
  webSentryRelease,
};
