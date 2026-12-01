import { spawnSync } from 'node:child_process';
import { createRequire } from 'node:module';
import { existsSync, readdirSync, readFileSync, rmSync } from 'node:fs';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { resolveExpoCli } from './expo-cli.mjs';

const require = createRequire(import.meta.url);
const { hasSentryAuthToken, sourceMapUploadArgs, webSentryRelease } = require('./sentry-properties.js');

export const distDirectory = 'dist';
export const webExportArgs = ['export', '--platform', 'web', '--source-maps', 'external'];
export const clientBundleScriptPattern = /<script[^>]+src=["'][^"']*_expo\/static\/js\//;

export function webExportEnv(env = process.env) {
  const sentryDsn =
    env.EXPO_PUBLIC_SENTRY_DSN || env.SENTRY_DSN_MOBILE_WEB || env.SENTRY_DSN_MOBILE;
  const sentryRelease = webSentryRelease(env);
  return {
    ...env,
    EXPO_PUBLIC_AGENT_UP_WORKSPACE_ID: env.AGENT_UP_WORKSPACE_ID,
    EXPO_PUBLIC_AGENT_UP_APPLICATION: env.AGENT_UP_APPLICATION,
    EXPO_PUBLIC_AGENT_UP_AUDIT_ENDPOINT: env.AGENT_UP_AUDIT_ENDPOINT,
    ...(sentryDsn ? { EXPO_PUBLIC_SENTRY_DSN: sentryDsn } : {}),
    ...(sentryRelease ? { EXPO_PUBLIC_SENTRY_RELEASE: sentryRelease } : {}),
  };
}

export function resolveSentryCli(resolve = require.resolve) {
  return resolve('@sentry/cli/bin/sentry-cli');
}

export function listSourceMapFiles(directory = distDirectory) {
  if (!existsSync(directory)) {
    return [];
  }

  const files = [];
  for (const entry of readdirSync(directory, { withFileTypes: true })) {
    const path = join(directory, entry.name);
    if (entry.isDirectory()) {
      files.push(...listSourceMapFiles(path));
      continue;
    }

    if (entry.isFile() && entry.name.endsWith('.map')) {
      files.push(path);
    }
  }

  return files;
}

export function removePublishedSourceMaps(directory = distDirectory) {
  for (const path of listSourceMapFiles(directory)) {
    rmSync(path);
  }
}

export function uploadWebSourceMaps({
  env = process.env,
  directory = distDirectory,
  spawn = spawnSync,
  resolveCli = resolveSentryCli,
} = {}) {
  if (!hasSentryAuthToken(env)) {
    return { uploaded: false };
  }

  const result = spawn(resolveCli(), sourceMapUploadArgs(env, directory), {
    stdio: 'inherit',
    env,
  });
  if (result.error) {
    throw result.error;
  }

  if (result.status) {
    throw new Error(`Sentry source map upload exited ${result.status}`);
  }

  return { uploaded: true };
}

export function cleanDist(directory = distDirectory) {
  if (existsSync(directory)) {
    rmSync(directory, { recursive: true, force: true });
  }
}

export function exportedHtmlIncludesClientBundle(html) {
  return clientBundleScriptPattern.test(html);
}

export function assertExportedHtmlHydrates(directory = distDirectory) {
  const html = readFileSync(join(directory, 'index.html'), 'utf8');
  if (!exportedHtmlIncludesClientBundle(html)) {
    throw new Error(
      'Static export HTML is missing the client bundle. src/app/+html.tsx must render bodyNodes from useServerDocumentContext().',
    );
  }
}

function runExport() {
  console.log('Exporting AgentUp.Mobile web build.');
  cleanDist();
  const result = spawnSync(resolveExpoCli(), webExportArgs, {
    stdio: 'inherit',
    env: webExportEnv(),
  });

  if (result.error) throw result.error;
  if (result.status) {
    process.exitCode = result.status;
    return;
  }

  assertExportedHtmlHydrates();
  try {
    uploadWebSourceMaps({ env: webExportEnv() });
  } catch (error) {
    console.error(error instanceof Error ? error.message : error);
    process.exitCode = 1;
    return;
  }

  removePublishedSourceMaps();
}

if (process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1]) {
  runExport();
}
