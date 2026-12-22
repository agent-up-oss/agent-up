import { spawnSync } from 'node:child_process';
import { appendFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';

// GitHub drops a job it finds no hosted runner for within fifteen minutes. It ran nothing, so
// running it again hides no failure. A job that got a runner is never rerun here.
export const maximumAttempts = 5;
const aggregate = 'Behavior matrix';
const unstartedMessage = /was not acquired by Runner of type hosted/i;

/** Decides from the finished run, its jobs, and the branch tip whether to rerun, and says why. */
export function decide({ run, jobs, annotations, tip }) {
  const no = reason => ({ rerun: false, reason });
  if (run.conclusion !== 'failure') return no(`The run ended as ${run.conclusion}.`);
  const bad = jobs.filter(job => !['success', 'skipped', 'neutral'].includes(job.conclusion) && job.name !== aggregate);
  const real = bad.filter(job => job.conclusion !== 'cancelled' || job.runner_name
    || !(annotations[job.id] ?? []).some(message => unstartedMessage.test(message)));
  if (real.length) return no(`Failed after it started: ${names(real)}.`);
  if (!bad.length) return no('No job was left without a runner.');
  if (run.run_attempt >= maximumAttempts) return no(`No runner after ${run.run_attempt} attempts: ${names(bad)}.`);
  // Rerunning a superseded run would cancel the newer one in the same concurrency group.
  if (tip !== run.head_sha) return no('The branch has moved on, so a newer run decides.');
  return { rerun: true, reason: `GitHub found no runner for: ${names(bad)}.` };
}

const names = jobs => jobs.map(job => job.name).sort().join(', ');

export function rerunUnstartedJobs({ repository, runId, api = callGitHub }) {
  const base = `repos/${repository}`;
  const run = api(`${base}/actions/runs/${runId}`);
  const jobs = [];
  for (let page = 1; ; page++) {
    const batch = api(`${base}/actions/runs/${runId}/jobs?filter=latest&per_page=100&page=${page}`).jobs;
    jobs.push(...batch);
    if (batch.length < 100) break;
  }
  const annotations = Object.fromEntries(jobs
    .filter(job => job.conclusion === 'cancelled' && !job.runner_name)
    .map(job => [job.id, api(`${base}/check-runs/${job.id}/annotations`).map(entry => entry.message)]));
  const branch = run.head_branch?.split('/').map(encodeURIComponent).join('/');
  const tip = run.head_repository && branch
    ? api(`repos/${run.head_repository.full_name}/git/ref/heads/${branch}`, { missing: null })?.object.sha
    : undefined;
  const decision = decide({ run, jobs, annotations, tip });
  if (decision.rerun) api(`${base}/actions/runs/${runId}/rerun-failed-jobs`, { method: 'POST' });
  return decision;
}

function callGitHub(path, { method = 'GET', missing } = {}) {
  const result = spawnSync('gh', ['api', '-X', method, path], { encoding: 'utf8', timeout: 60_000, maxBuffer: 32 * 1024 * 1024 });
  if (result.status === 0) return result.stdout.trim() ? JSON.parse(result.stdout) : undefined;
  if (missing !== undefined && /HTTP 404/.test(result.stderr ?? '')) return missing;
  throw new Error(`${method} ${path} failed: ${result.stderr ?? result.error?.message}`);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const { rerun, reason } = rerunUnstartedJobs({ repository: process.env.GITHUB_REPOSITORY, runId: process.env.RUN_ID });
  const line = `${rerun ? 'Rerunning' : 'Not rerunning'}. ${reason}`;
  console.log(line);
  if (process.env.GITHUB_STEP_SUMMARY) appendFileSync(process.env.GITHUB_STEP_SUMMARY, `${line}\n`);
}
