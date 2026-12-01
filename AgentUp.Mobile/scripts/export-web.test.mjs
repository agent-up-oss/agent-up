import assert from 'node:assert/strict';
import { existsSync, mkdirSync, writeFileSync } from 'node:fs';
import { mkdtempSync } from 'node:fs';
import { join } from 'node:path';
import { tmpdir } from 'node:os';
import test from 'node:test';
import { assertExportedHtmlHydrates, cleanDist, exportedHtmlIncludesClientBundle, webExportEnv } from './export-web.mjs';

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
