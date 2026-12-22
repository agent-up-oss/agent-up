import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import test from 'node:test';
import { decide, maximumAttempts, rerunUnstartedJobs } from './rerun-unstarted-jobs.mjs';

const dropped = 'The job was not acquired by Runner of type hosted even after multiple attempts';
const run = { conclusion: 'failure', run_attempt: 1, head_sha: 'a1', head_branch: 'claude/topic', head_repository: { full_name: 'fork/agent-up' } };
const matrix = { id: 1, name: 'Behavior matrix', conclusion: 'failure', runner_name: 'GitHub Actions 1' };
const unstarted = { id: 2, name: 'Mobile · Sign-in on iOS', conclusion: 'cancelled', runner_name: '' };
const passed = { id: 3, name: 'Docs', conclusion: 'success', runner_name: 'GitHub Actions 2' };
const given = overrides => decide({ run, jobs: [matrix, unstarted, passed], annotations: { 2: [dropped] }, tip: 'a1', ...overrides });

test('a job GitHub found no runner for is run again', () => {
  assert.deepEqual(given(), { rerun: true, reason: 'GitHub found no runner for: Mobile · Sign-in on iOS.' });
});

test('a job that started and failed is never retried, even beside an unstarted one', () => {
  for (const job of [
    { id: 4, name: 'Broken', conclusion: 'failure', runner_name: 'GitHub Actions 3' },
    { id: 4, name: 'Broken', conclusion: 'timed_out', runner_name: 'GitHub Actions 3' },
    { id: 4, name: 'Broken', conclusion: 'cancelled', runner_name: 'GitHub Actions 3' },
    { id: 4, name: 'Broken', conclusion: 'cancelled', runner_name: '' },
  ]) {
    const decision = given({ jobs: [matrix, unstarted, job] });
    assert.equal(decision.rerun, false);
    assert.match(decision.reason, /Broken/);
  }
});

test('a matrix that is red on its own, a cancelled run, a spent budget and a superseded commit are left alone', () => {
  assert.equal(given({ jobs: [matrix, passed] }).rerun, false);
  assert.equal(given({ run: { ...run, conclusion: 'cancelled' } }).rerun, false);
  assert.equal(given({ run: { ...run, run_attempt: maximumAttempts } }).rerun, false);
  assert.equal(given({ tip: 'b2' }).rerun, false);
  assert.equal(given({ tip: undefined }).rerun, false);
});

test('it reads every page of jobs and the head repository, then reruns once', () => {
  const calls = [];
  const filler = Array.from({ length: 100 }, (_, index) => ({ ...passed, id: 100 + index }));
  const decision = rerunUnstartedJobs({
    repository: 'o/r',
    runId: '7',
    api: (path, options) => {
      calls.push(`${options?.method ?? 'GET'} ${path}`);
      if (path.endsWith('/runs/7')) return run;
      if (path.endsWith('page=1')) return { jobs: filler };
      if (path.endsWith('page=2')) return { jobs: [matrix, unstarted] };
      if (path.endsWith('/annotations')) return [{ message: dropped }];
      if (path.includes('/git/ref/')) return { object: { sha: 'a1' } };
      return undefined;
    },
  });
  assert.equal(decision.rerun, true);
  assert.ok(calls.includes('GET repos/fork/agent-up/git/ref/heads/claude/topic'));
  assert.deepEqual(calls.filter(call => call.startsWith('POST')), ['POST repos/o/r/actions/runs/7/rerun-failed-jobs']);
});

test('the workflow follows the pipeline by its real name and never checks out the change it judges', () => {
  const read = name => readFileSync(new URL(`../workflows/${name}`, import.meta.url), 'utf8');
  const workflow = read('rerun-unstarted-jobs.yml');
  const pipeline = /^name: (.+)$/m.exec(read('ci.yml'))[1];
  assert.ok(workflow.includes(`workflows: ["${pipeline}"]`));
  assert.ok(!/^\s+ref:/m.test(workflow));
});
