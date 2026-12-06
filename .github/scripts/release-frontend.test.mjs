import assert from 'node:assert/strict';
import { spawnSync } from 'node:child_process';
import { mkdtempSync, mkdirSync, readFileSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const script = fileURLToPath(new URL('./upload-release-artifacts.sh', import.meta.url));
const config = JSON.parse(readFileSync(new URL('../../.releaserc.json', import.meta.url), 'utf8'));
const frontend = 'agent-up-web.tar.gz';
const assets = config.plugins.find(plugin => Array.isArray(plugin) && plugin[0] === '@semantic-release/github')[1].assets;

test('release preparation refuses a missing frontend and includes its checksum and manifest entry', () => {
  const cwd = mkdtempSync(join(tmpdir(), 'release-frontend-'));
  const directory = join(cwd, 'release-artifacts');
  mkdirSync(directory);
  for (const { path } of assets) {
    const name = path.split('/').at(-1);
    if (name.includes('*') || [frontend, 'agent-up-jetbrains-plugin.zip', 'manifest.json', 'checksums.sha256'].includes(name)) continue;
    writeFileSync(join(directory, name), 'fixture');
  }
  const run = () => spawnSync('bash', [script, '1.2.3'], {
    cwd, encoding: 'utf8', env: { ...process.env, INCLUDE_JETBRAINS_PLUGIN: 'false' },
  });
  const missing = run();
  assert.equal(missing.status, 1, missing.stderr);
  assert.match(missing.stderr, /Missing expected release artifact: release-artifacts\/agent-up-web.tar.gz/);
  writeFileSync(join(directory, frontend), 'frontend fixture');
  const complete = run();
  assert.equal(complete.status, 0, complete.stderr);
  assert.ok(JSON.parse(readFileSync(join(directory, 'manifest.json'), 'utf8')).artifacts.includes(frontend));
  assert.match(readFileSync(join(directory, 'checksums.sha256'), 'utf8'), /[a-f0-9]{64}  agent-up-web.tar.gz/);
  assert.ok(assets.some(asset => asset.path === `release-artifacts/${frontend}`));
});
