import assert from 'node:assert/strict';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { mkdtempSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import test from 'node:test';
import {
  assertExportedHtmlHydrates,
  cleanDist,
  exportedHtmlIncludesClientBundle,
  listSourceMapFiles,
  removePublishedSourceMaps,
  uploadWebSourceMaps,
  webExportArgs,
  webExportEnv,
} from './export-web.mjs';

test('cleanDist removes an existing export directory', () => {
  const root = mkdtempSync(join(tmpdir(), 'agent-up-export-'));
  const dist = join(root, 'dist');
  mkdirSync(join(dist, 'workspaces'), { recursive: true });
  writeFileSync(join(dist, 'workspaces', 'index.html'), '<html>old route</html>');

  cleanDist(dist);

  assert.equal(existsSync(dist), false);
});

test('cleanDist is a no-op when the export directory is missing', () => {
  const root = mkdtempSync(join(tmpdir(), 'agent-up-export-'));
  const dist = join(root, 'missing-dist');

  cleanDist(dist);

  assert.equal(existsSync(dist), false);
});

test('web export emits external source maps for Sentry then strips them from dist', () => {
  assert.deepEqual(webExportArgs, ['export', '--platform', 'web', '--source-maps', 'external']);
});

test('webExportEnv forwards the Mobile Sentry DSN into Expo public env', () => {
  const env = webExportEnv({
    SENTRY_DSN_MOBILE: 'https://public@sentry.example/1',
    AGENT_UP_WORKSPACE_ID: 'workspace-1',
  });

  assert.equal(env.EXPO_PUBLIC_SENTRY_DSN, 'https://public@sentry.example/1');
  assert.equal(env.EXPO_PUBLIC_AGENT_UP_WORKSPACE_ID, 'workspace-1');
});

test('webExportEnv prefers the Cloudflare web DSN over the legacy Mobile DSN', () => {
  const env = webExportEnv({
    SENTRY_DSN_MOBILE_WEB: 'https://web@sentry.example/2',
    SENTRY_DSN_MOBILE: 'https://legacy@sentry.example/1',
  });

  assert.equal(env.EXPO_PUBLIC_SENTRY_DSN, 'https://web@sentry.example/2');
});

test('webExportEnv keeps an already-set Expo public DSN', () => {
  const env = webExportEnv({
    EXPO_PUBLIC_SENTRY_DSN: 'https://public@sentry.example/3',
    SENTRY_DSN_MOBILE_WEB: 'https://web@sentry.example/2',
  });

  assert.equal(env.EXPO_PUBLIC_SENTRY_DSN, 'https://public@sentry.example/3');
});

test('webExportEnv leaves Sentry unset when no DSN is provided', () => {
  const env = webExportEnv({ AGENT_UP_APPLICATION: 'Mobile' });

  assert.equal(env.EXPO_PUBLIC_SENTRY_DSN, undefined);
});

test('webExportEnv forwards the Pages commit as the Sentry release', () => {
  const env = webExportEnv({
    CF_PAGES_COMMIT_SHA: 'abc123',
    SENTRY_AUTH_TOKEN: 'sntrys_example',
  });

  assert.equal(env.EXPO_PUBLIC_SENTRY_RELEASE, 'abc123');
  assert.equal(env.SENTRY_AUTH_TOKEN, 'sntrys_example');
});

test('uploadWebSourceMaps is a no-op without an organization token', () => {
  let spawned = false;
  const result = uploadWebSourceMaps({
    env: {},
    spawn() {
      spawned = true;
      return { status: 0 };
    },
  });

  assert.deepEqual(result, { uploaded: false });
  assert.equal(spawned, false);
});

test('uploadWebSourceMaps invokes sentry-cli against the web project', () => {
  const calls = [];
  const result = uploadWebSourceMaps({
    env: { SENTRY_AUTH_TOKEN: 'sntrys_example', EXPO_PUBLIC_SENTRY_RELEASE: '1.2.3+4' },
    directory: 'dist',
    resolveCli: () => '/tmp/sentry-cli',
    spawn(cli, args, options) {
      calls.push({ cli, args, env: options.env });
      return { status: 0 };
    },
  });

  assert.deepEqual(result, { uploaded: true });
  assert.equal(calls.length, 1);
  assert.equal(calls[0].cli, '/tmp/sentry-cli');
  assert.deepEqual(calls[0].args, [
    'sourcemaps',
    'upload',
    '--org',
    'agent-up-oss',
    '--project',
    'agent-up-mobile-web',
    '--url',
    'https://de.sentry.io',
    '--release',
    '1.2.3+4',
    'dist',
  ]);
  assert.equal(calls[0].env.SENTRY_AUTH_TOKEN, 'sntrys_example');
});

test('uploadWebSourceMaps fails the export when sentry-cli exits non-zero', () => {
  assert.throws(
    () =>
      uploadWebSourceMaps({
        env: { SENTRY_AUTH_TOKEN: 'sntrys_example' },
        resolveCli: () => '/tmp/sentry-cli',
        spawn: () => ({ status: 2 }),
      }),
    /exited 2/,
  );
});

test('removePublishedSourceMaps deletes map files and leaves the bundle', () => {
  const root = mkdtempSync(join(tmpdir(), 'agent-up-export-'));
  mkdirSync(join(root, '_expo', 'static', 'js'), { recursive: true });
  writeFileSync(join(root, '_expo', 'static', 'js', 'entry.js'), 'console.log(1)');
  writeFileSync(join(root, '_expo', 'static', 'js', 'entry.js.map'), '{}');

  assert.deepEqual(listSourceMapFiles(root), [join(root, '_expo', 'static', 'js', 'entry.js.map')]);
  removePublishedSourceMaps(root);
  assert.equal(existsSync(join(root, '_expo', 'static', 'js', 'entry.js.map')), false);
  assert.equal(existsSync(join(root, '_expo', 'static', 'js', 'entry.js')), true);
});

test('exportedHtmlIncludesClientBundle requires the Expo client script tag', () => {
  assert.equal(
    exportedHtmlIncludesClientBundle('<script src="/_expo/static/js/web/entry-abc.js"></script>'),
    true,
  );
  assert.equal(
    exportedHtmlIncludesClientBundle('<script id="_R_">globalThis.__EXPO_ROUTER_HYDRATE__=true;</script>'),
    false,
  );
});

test('assertExportedHtmlHydrates rejects HTML that cannot hydrate', () => {
  const root = mkdtempSync(join(tmpdir(), 'agent-up-export-'));
  writeFileSync(join(root, 'index.html'), '<html><body><div id="root"></div></body></html>');
  assert.throws(() => assertExportedHtmlHydrates(root), /client bundle/);
});

test('assertExportedHtmlHydrates accepts HTML with the client bundle', () => {
  const root = mkdtempSync(join(tmpdir(), 'agent-up-export-'));
  writeFileSync(join(root, 'index.html'), '<script src="/_expo/static/js/web/entry-abc.js"></script>');
  assert.doesNotThrow(() => assertExportedHtmlHydrates(root));
});
