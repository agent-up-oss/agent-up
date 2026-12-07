import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { forgejoImage, pullForgejoImage } from './pull-forgejo-image.mjs';

const missing = { status: 1, stderr: 'No such image' };
const unavailable = { status: 1, stderr: 'unexpected status from HEAD request: 503 Service Unavailable' };

function fixture(results) {
  const calls = [];
  const waits = [];
  return {
    calls, waits,
    options: {
      run: args => {
        calls.push(args);
        assert.ok(results.length > 0, 'unexpected extra Docker invocation');
        return results.shift();
      },
      pause: async ms => { waits.push(ms); },
      log: () => {},
    },
  };
}

test('both Forgejo runners provision the image pinned by the live fixture before tests', () => {
  const host = readFileSync(new URL('../../AgentUp.Capabilities.Forgejo.Tests/Support/ForgejoLiveHost.cs', import.meta.url), 'utf8');
  assert.ok(host.includes(`"${forgejoImage}"`));
  for (const runner of ['run-forgejo-e2e.sh', 'run-agent-e2e.sh']) {
    const script = readFileSync(new URL(runner, import.meta.url), 'utf8');
    const provision = script.indexOf('node .github/scripts/pull-forgejo-image.mjs');
    assert.ok(provision >= 0 && provision < script.indexOf('dotnet '), runner);
  }
});

test('reuses the exact pinned local image without contacting the registry', async () => {
  const f = fixture([{ status: 0 }]);
  assert.equal(await pullForgejoImage(f.options), 0);
  assert.deepEqual(f.calls, [['image', 'inspect', forgejoImage]]);
  assert.deepEqual(f.waits, []);
});

test('recovers the observed Codeberg 503 before running tests', async () => {
  const f = fixture([missing, unavailable, unavailable, { status: 0 }]);
  assert.equal(await pullForgejoImage(f.options), 0);
  assert.deepEqual(f.waits, [5000, 10000]);
  assert.ok(f.calls.slice(1).every(args => args[0] === 'pull' && args[1] === forgejoImage));
});

test('persistent registry failure exhausts five pulls and remains a failure', async () => {
  const f = fixture([missing, ...Array(5).fill(unavailable)]);
  assert.equal(await pullForgejoImage(f.options), 1);
  assert.equal(f.calls.length, 6);
  assert.deepEqual(f.waits, [5000, 10000, 20000, 40000]);
});

for (const stderr of ['unauthorized: authentication required', 'manifest unknown', 'Cannot connect to the Docker daemon']) {
  test(`fails immediately for ${stderr}`, async () => {
    const f = fixture([missing, { status: 1, stderr }]);
    assert.equal(await pullForgejoImage(f.options), 1);
    assert.equal(f.calls.length, 2);
    assert.deepEqual(f.waits, []);
  });
}

for (const result of [
  { status: null, error: Object.assign(new Error('pull timed out'), { code: 'ETIMEDOUT' }) },
  { status: 1, stderr: '429 Too Many Requests' },
  { status: 1, stderr: 'connection reset by peer' },
]) {
  test(`recovers transient failure: ${result.stderr ?? result.error.message}`, async () => {
    const f = fixture([missing, result, { status: 0 }]);
    assert.equal(await pullForgejoImage(f.options), 0);
    assert.deepEqual(f.waits, [5000]);
  });
}
