import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';

const root = join(dirname(fileURLToPath(import.meta.url)), '..');
const retryAction = 'upload-artifact-retry';
const retry = readFileSync(join(root, `actions/${retryAction}/action.yml`), 'utf8');
const verdict = readFileSync(join(root, 'actions/record-verdict/action.yml'), 'utf8');
const payloads = readFileSync(join(root, 'actions/build-payloads/action.yml'), 'utf8');
const ci = readFileSync(join(root, 'workflows/ci.yml'), 'utf8');

test('retries CreateArtifact three times and overwrites on later attempts', () => {
  assert.equal([...retry.matchAll(/uses: actions\/upload-artifact@v7/g)].length, 3);
  assert.equal([...retry.matchAll(/continue-on-error: true/g)].length, 3);
  assert.match(retry, /id: attempt1[\s\S]*id: attempt2[\s\S]*id: attempt3/);
  assert.equal(retry.includes("overwrite: ${{ inputs.overwrite == 'true' }}"), true);
  assert.equal([...retry.matchAll(/^\s+overwrite: true$/gm)].length, 2);
  assert.match(retry, /Artifact upload failed after 3 attempts/);
});

test('release-critical uploads use the retry action', () => {
  const retryUses = 'uses: ./.github/actions/upload-artifact-retry';
  assert.equal(verdict.includes(retryUses), true);
  assert.equal(verdict.includes('uses: actions/upload-artifact@'), false);
  assert.equal([...payloads.matchAll(/uses: \.\/\.github\/actions\/upload-artifact-retry/g)].length, 6);
  assert.equal(payloads.includes('uses: actions/upload-artifact@'), false);
  assert.equal(ci.includes(`${retryUses}\n        with:\n          name: package-\${{ matrix.platform }}-\${{ matrix.rid }}`), true);
  assert.equal(ci.includes(`${retryUses}\n        if: \${{ matrix.leg == 'au-check' }}`), true);
  assert.equal(ci.includes(`${retryUses}\n        if: \${{ matrix.leg == 'jetbrains-plugin' && needs.version.outputs.plugin_changed == 'true' }}`), true);
});
