import assert from 'node:assert/strict';
import test from 'node:test';
import type { OfferedIssue, QueuedTask } from '../models/TaskQueue';
import type { TaskSourcePull } from '../models/TaskSource';
import { repositoryCounts, taskDetail, UNKNOWN_COUNT } from './TaskRepositoryProvider';

const repository = 'shop/store';

function task(id: string, number: number, held: string | null, owner = 'shop', name = 'store'): QueuedTask {
  return {
    id, owner, repository: name, number, title: `Task ${number}`, url: `https://host/${number}`,
    targetWorkspaceId: null, heldByWorkspaceId: held,
  };
}

function issue(id: string, number: number, body?: string): OfferedIssue {
  return { id, number, title: `Issue ${number}`, url: `https://host/issues/${number}`, body };
}

function pull(id: string, reviews: Array<[string, string]>, body?: string): TaskSourcePull {
  return {
    id, number: Number(id.replace(/\D/g, '')), title: `Pull ${id}`, url: `https://host/pull/${id}`, body,
    reviews: reviews.map(([kind, standing]) => ({ kind, standing })),
  };
}

const working = [task('w1', 44, 'bob'), task('w2', 45, 'mia', 'other', 'repo')];
const queue = [task('q1', 51, null), task('q2', 52, null), task('q3', 53, null)];
const work = {
  issues: [issue('i1', 57, '## Cart\n\nThe badge lags.'), issue('i2', 58), issue('i3', 59)],
  pulls: [
    pull('p1', [['devReviewer', 'reviewing'], ['pmReviewer', 'waiting']]),
    pull('p2', [['devReviewer', 'waiting'], ['pmReviewer', 'reviewed']]),
    pull('p3', [['devReviewer', 'reviewed']], 'Moves the **cart** badge.'),
  ],
};

test('a repository counts its issues as active, queued and open, and only its own', () => {
  assert.equal(repositoryCounts({ repository, queue, working, work }).issues, '1/3/3');
});

test('each kind of review counts what is under review now against what still needs it', () => {
  const counts = repositoryCounts({ repository, queue, working, work });
  assert.equal(counts.dev, '1/2');
  assert.equal(counts.pm, '0/1');
});

test('a repository not read yet still counts its tasks and marks what it does not know', () => {
  assert.deepEqual(repositoryCounts({ repository, queue, working, work: undefined }), {
    issues: `1/3/${UNKNOWN_COUNT}`,
    dev: UNKNOWN_COUNT,
    pm: UNKNOWN_COUNT,
  });
});

test('an open issue opens with its description as markdown', () => {
  const detail = taskDetail('i1', { repository, queue, working, work, names: new Map() });
  assert.equal(detail?.title, '#57 · Issue 57');
  assert.equal(detail?.markdown, '## Cart\n\nThe badge lags.');
  assert.equal(detail?.url, 'https://host/issues/57');
});

test('a task a member holds names who holds it and where it stands', () => {
  const detail = taskDetail('w1', { repository, queue, working, work, names: new Map([['bob', 'Bob']]) });
  assert.equal(detail?.meta, 'shop/store · In progress · Bob');
  assert.equal(detail?.markdown, '_No description._');
});

test('a review row opens its pull request with the kind and standing of that review', () => {
  const detail = taskDetail('p3:devReviewer', { repository, queue, working, work, names: new Map() });
  assert.equal(detail?.meta, 'shop/store · Dev review · Reviewed');
  assert.equal(detail?.markdown, 'Moves the **cart** badge.');
});

test('a row the board no longer holds opens nothing', () => {
  assert.equal(taskDetail('gone', { repository, queue, working, work, names: new Map() }), null);
});
