import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { createRequire } from 'node:module';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const require = createRequire(import.meta.url);
const {
  canvasColor,
  createMobileExpoConfig,
  createSentryExpoPluginEntry,
  iosBundleId,
  androidPackageName,
  pluginName,
  sentryExpoPlugin,
  sentryExpoPluginEntry,
  iosLaunchAbortGuardsPlugin,
} = require('./mobile-expo-config.js');
const { sentryProjects, sentryOrganization, sentryUrl } = require('./sentry-properties.js');
const { agentUpTheme } = require('../../AgentUp.DesignSystem/dist/web/tokens.cjs');
const appJson = require('../app.json');

const scriptDirectory = dirname(fileURLToPath(import.meta.url));
const mobileRoot = join(scriptDirectory, '..');

function pngSize(path) {
  const bytes = readFileSync(path);
  assert.equal(bytes.subarray(0, 8).toString('binary'), '\x89PNG\r\n\x1a\n');
  return {
    width: bytes.readUInt32BE(16),
    height: bytes.readUInt32BE(20),
  };
}

test('uses the design-system canvas token and the themassiveone store ids', () => {
  assert.equal(iosBundleId, 'net.themassiveone.agent-up.ios');
  assert.equal(androidPackageName, 'net.themassiveone.agentup.android');
  assert.equal(canvasColor, agentUpTheme.colors.canvas);
});

test('keeps local app.json version and a local version code of 1', () => {
  const config = createMobileExpoConfig(appJson, {});

  assert.equal(config.expo.version, '0.1.0');
  assert.equal(config.expo.ios.bundleIdentifier, iosBundleId);
  assert.equal(config.expo.ios.buildNumber, '1');
  assert.equal(config.expo.ios.infoPlist.ITSAppUsesNonExemptEncryption, false);
  assert.equal(config.expo.android.package, androidPackageName);
  assert.equal(config.expo.android.versionCode, 1);
  assert.equal(config.expo.android.adaptiveIcon.backgroundColor, canvasColor);
  assert.equal(config.expo.splash, undefined);
  const splashPlugin = config.expo.plugins.find((plugin) => pluginName(plugin) === 'expo-splash-screen');
  assert.deepEqual(splashPlugin, [
    'expo-splash-screen',
    {
      image: './assets/icon.png',
      resizeMode: 'contain',
      backgroundColor: canvasColor,
    },
  ]);
  assert.equal(config.expo.web.bundler, 'metro');
  assert.equal(config.expo.web.output, 'static');
  assert.deepEqual(
    config.expo.plugins.find((plugin) => pluginName(plugin) === 'expo-router'),
    ['expo-router', { asyncRoutes: { web: false } }],
  );
});

test('appends the Sentry Expo plugin after splash without native-before-JS init', () => {
  const config = createMobileExpoConfig(appJson, {});
  assert.deepEqual(config.expo.plugins.at(-1), sentryExpoPluginEntry);
  assert.equal(sentryExpoPluginEntry[1].disableAutoUpload, true);
  assert.equal(sentryExpoPluginEntry[1].organization, sentryOrganization);
  assert.equal(sentryExpoPluginEntry[1].url, sentryUrl);
  assert.equal(sentryExpoPluginEntry[1].useNativeInit, undefined);
  assert.equal(Object.hasOwn(sentryExpoPluginEntry[1], 'authToken'), false);
  assert.ok(config.expo.plugins.some((plugin) => pluginName(plugin) === 'expo-splash-screen'));
});

test('enables native source map upload when the organization token is present', () => {
  const env = {
    SENTRY_AUTH_TOKEN: 'sntrys_example',
    SENTRY_PROJECT: sentryProjects.android,
  };
  const config = createMobileExpoConfig(appJson, env);
  assert.deepEqual(config.expo.plugins.at(-1), createSentryExpoPluginEntry(env));
  assert.equal(config.expo.plugins.at(-1)[1].disableAutoUpload, false);
  assert.equal(config.expo.plugins.at(-1)[1].project, sentryProjects.android);
  assert.equal(Object.hasOwn(config.expo.plugins.at(-1)[1], 'authToken'), false);
});

test('registers the iOS launch abort guards before Sentry', () => {
  const config = createMobileExpoConfig(appJson, {});
  const plugins = config.expo.plugins.map(pluginName);
  assert.ok(plugins.includes(iosLaunchAbortGuardsPlugin));
  assert.ok(plugins.indexOf(iosLaunchAbortGuardsPlugin) < plugins.indexOf(sentryExpoPlugin));
});

test('keeps a single iOS launch abort plugin even when one is already listed', () => {
  const config = createMobileExpoConfig({
    ...appJson,
    expo: {
      ...appJson.expo,
      plugins: [...appJson.expo.plugins, iosLaunchAbortGuardsPlugin],
    },
  }, {});

  const abortPlugins = config.expo.plugins.filter(
    (plugin) => pluginName(plugin) === iosLaunchAbortGuardsPlugin,
  );
  assert.deepEqual(abortPlugins, [iosLaunchAbortGuardsPlugin]);
});

test('keeps a single Sentry Expo plugin after splash even when one is already listed', () => {
  const config = createMobileExpoConfig({
    ...appJson,
    expo: {
      ...appJson.expo,
      plugins: [
        ...appJson.expo.plugins,
        sentryExpoPlugin,
        [sentryExpoPlugin, { useNativeInit: true }],
      ],
    },
  }, {});

  const sentryPlugins = config.expo.plugins.filter(
    (plugin) => pluginName(plugin) === sentryExpoPlugin,
  );
  assert.deepEqual(sentryPlugins, [sentryExpoPluginEntry]);
  assert.deepEqual(config.expo.plugins.at(-1), sentryExpoPluginEntry);
  assert.ok(config.expo.plugins.some((plugin) => pluginName(plugin) === 'expo-splash-screen'));
});

test('overlays CI marketing version and store build number', () => {
  const config = createMobileExpoConfig(appJson, {
    AGENTUP_MOBILE_VERSION: '2.3.4',
    AGENTUP_MOBILE_VERSION_CODE: '99',
  });

  assert.equal(config.expo.version, '2.3.4');
  assert.equal(config.expo.ios.buildNumber, '99');
  assert.equal(config.expo.android.versionCode, 99);
});

test('rejects a non-semver marketing version and a non-positive version code', () => {
  assert.throws(
    () => createMobileExpoConfig(appJson, { AGENTUP_MOBILE_VERSION: 'android-v1.2.3' }),
    /not X\.Y\.Z/,
  );
  assert.throws(
    () => createMobileExpoConfig(appJson, { AGENTUP_MOBILE_VERSION_CODE: '0' }),
    /positive integer/,
  );
  assert.throws(
    () => createMobileExpoConfig(appJson, { AGENTUP_MOBILE_VERSION_CODE: '01' }),
    /positive integer/,
  );
});

test('commits 1024px store icons scaled from the PWA 512px mark', () => {
  assert.deepEqual(pngSize(join(mobileRoot, 'public', 'agent-up-icon-512.png')), { width: 512, height: 512 });
  assert.deepEqual(pngSize(join(mobileRoot, 'assets', 'icon.png')), { width: 1024, height: 1024 });
  assert.deepEqual(pngSize(join(mobileRoot, 'assets', 'adaptive-icon.png')), { width: 1024, height: 1024 });
});
