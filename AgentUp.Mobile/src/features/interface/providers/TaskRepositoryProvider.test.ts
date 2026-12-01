import assert from 'node:assert/strict';
import test from 'node:test';
import type { OfferedIssue, QueuedTask } from '../models/TaskQueue';
import type { TaskSourcePull } from '../models/TaskSource';
import { avatarHue, commentAge, conversationView, epicManagers, labelPaint, repositoryCounts, taskDetail, UNKNOWN_COUNT } from './TaskRepositoryProvider';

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

const labelled: OfferedIssue = {
  ...issue('i9', 51, 'Anchors'),
  labels: [{ name: 'docs', color: '0075ca' }, { name: '' }],
  author: 'frank',
  comments: 2,
};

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

test('an issue already picked counts as active or queued, not as open', () => {
  const picked = { issues: [issue('i1', 51), issue('i2', 44), issue('i3', 60)], pulls: [] };
  assert.equal(repositoryCounts({ repository, queue, working: [task('w1', 44, 'bob')], work: picked }).issues, '1/3/1');
});

test('a task with the same id in another repository is not the one opened', () => {
  const elsewhere = [task('q1', 9, null, 'other', 'repo')];
  assert.equal(taskDetail('q1', { repository, queue: elsewhere, working: [], work, names: new Map() }), null);
});

test('each kind of review counts what is under review now against what still needs it', () => {
  const counts = repositoryCounts({ repository, queue, working, work });
  assert.equal(counts.dev, '1/2');
  assert.equal(counts.pm, '0/1');
  assert.equal(counts.epics, '0');
});

test('an open epic counts on the repository card', () => {
  const withEpic = { ...work, epics: [{ id: 'M-1', number: 1, title: 'Checkout', url: 'u', openTickets: 2, closedTickets: 1, kind: 'milestone' }] };
  assert.equal(repositoryCounts({ repository, queue, working, work: withEpic }).epics, '1');
});

test('a repository not read yet still counts its tasks and marks what it does not know', () => {
  assert.deepEqual(repositoryCounts({ repository, queue, working, work: undefined }), {
    issues: `1/3/${UNKNOWN_COUNT}`,
    dev: UNKNOWN_COUNT,
    pm: UNKNOWN_COUNT,
    epics: UNKNOWN_COUNT,
  });
});

test('an open issue opens with its description as markdown', () => {
  const detail = taskDetail('i1', { repository, queue, working, work, names: new Map() });
  assert.equal(detail?.title, '#57 · Issue 57');
  assert.equal(detail?.meta, 'Open issue');
  assert.equal(detail?.markdown, '## Cart\n\nThe badge lags.');
  assert.equal(detail?.url, 'https://host/issues/57');
});

test('an open epic opens with how many tickets it still holds', () => {
  const withEpic = {
    ...work,
    epics: [{ id: 'M-1', number: 1, title: 'Checkout', url: 'https://host/milestones/1', body: 'Keep the cart.', openTickets: 2, closedTickets: 1, kind: 'milestone' }],
  };
  const detail = taskDetail('M-1', { repository, queue, working, work: withEpic, names: new Map() });
  assert.equal(detail?.title, '#1 · Checkout');
  assert.equal(detail?.meta, 'Epic · 1 closed / 2 open');
  assert.equal(detail?.markdown, 'Keep the cart.');
  assert.equal(detail?.kind, 'epic');
});

test('an epic lists its tickets, open first, and a ticket opens back to that epic', () => {
  const withEpic = {
    ...work,
    epics: [{
      id: 'M-1', number: 1, title: 'Checkout', url: 'https://host/milestones/1', body: 'Keep the cart.',
      openTickets: 2, closedTickets: 1, kind: 'milestone',
      tickets: [
        { id: 'I-12', number: 12, title: 'Remember the cart', url: 'https://host/issues/12', state: 'closed' },
        { id: 'I-57', number: 57, title: 'Issue 57', url: 'https://host/issues/57', state: 'open', assigneeLogin: 'bob' },
      ],
    }],
  };
  const epic = taskDetail('M-1', { repository, queue, working, work: withEpic, names: new Map() });
  const ticket = taskDetail('I-57', { repository, queue, working, work: withEpic, names: new Map() });
  assert.deepEqual(epic?.tickets.map(item => [item.number, item.state]), [[57, 'open'], [12, 'closed']]);
  assert.deepEqual(ticket?.epic, { id: 'M-1', number: 1, title: 'Checkout' });
  assert.equal(ticket?.kind, 'issue');
});

test('a closed ticket that is no longer an open issue still opens from the epic', () => {
  const withEpic = {
    issues: [],
    pulls: [],
    epics: [{
      id: 'M-1', number: 1, title: 'Checkout', url: 'u', openTickets: 0, closedTickets: 1,
      tickets: [{ id: 'I-12', number: 12, title: 'Remember the cart', url: 'https://host/issues/12', state: 'closed', body: 'Saved.' }],
    }],
  };
  const detail = taskDetail('I-12', { repository, queue: [], working: [], work: withEpic, names: new Map() });
  assert.equal(detail?.meta, 'Closed ticket');
  assert.equal(detail?.markdown, 'Saved.');
  assert.deepEqual(detail?.epic, { id: 'M-1', number: 1, title: 'Checkout' });
});

test('epic managers on the repository are the ones the epic names', () => {
  const team = [
    { workspaceId: 'bob', displayName: 'Bob', memberKind: 'Author' as const },
    { workspaceId: 'mia', displayName: 'Mia', memberKind: 'EpicManager' as const },
    { workspaceId: 'ola', displayName: 'Ola', memberKind: 'EpicManager' as const },
  ];
  const members = [{ workspaceId: 'mia', displayName: 'Mia', initials: 'M' }];
  assert.deepEqual(epicManagers(team, members), [{ workspaceId: 'mia', displayName: 'Mia', initials: 'M' }]);
  assert.deepEqual(epicManagers(team, []).map(item => item.workspaceId), ['mia', 'ola']);
});

test('a task a member holds names who holds it and where it stands', () => {
  const detail = taskDetail('w1', { repository, queue, working, work, names: new Map([['bob', 'Bob']]) });
  assert.equal(detail?.meta, 'In progress · Bob');
  assert.equal(detail?.markdown, '_No description._');
});

test('a review row opens its pull request with the kind and standing of that review', () => {
  const detail = taskDetail('p3:devReviewer', { repository, queue, working, work, names: new Map() });
  assert.equal(detail?.meta, 'Dev review · Reviewed');
  assert.equal(detail?.markdown, 'Moves the **cart** badge.');
});

test('a row the board no longer holds opens nothing', () => {
  assert.equal(taskDetail('gone', { repository, queue, working, work, names: new Map() }), null);
});

test('a queued task carries its issue\'s labels, author and comment count, and its own description', () => {
  const detail = taskDetail('q1', {
    repository, queue: [{ ...task('q1', 51, null), body: 'Picked body' }], working: [],
    work: { issues: [{ ...labelled, body: '' }], pulls: [] }, names: new Map(),
  });
  assert.deepEqual(detail?.labels, [{ name: 'docs', color: '0075ca' }]);
  assert.deepEqual([detail?.author, detail?.commentCount, detail?.number], ['frank', 2, 51]);
  assert.equal(detail?.markdown, 'Picked body');
});

test('a task the host says nothing more about has no labels, author or comments', () => {
  const detail = taskDetail('i2', { repository, queue, working, work, names: new Map() });
  assert.deepEqual([detail?.labels, detail?.author, detail?.commentCount], [[], null, 0]);
});

test('a label is painted as a tint of the host colour with text light enough to read', () => {
  assert.deepEqual(labelPaint('#d73a4a'), { background: '#d73a4a2e', border: '#d73a4a73', text: '#eb9da5' });
  assert.equal(labelPaint('red'), null);
  assert.equal(labelPaint(null), null);
});

test('an avatar hue is the same hash the scenes use', () => {
  // 'B' is code unit 66, and 66 % 8 is 2.
  assert.equal(avatarHue('B'), 2);
  assert.ok(avatarHue('LU') >= 0 && avatarHue('LU') < 8);
});

test('a comment age reads short: now, minutes, hours, days, then the date', () => {
  const now = new Date('2026-03-10T12:00:00Z');
  assert.equal(commentAge('2026-03-10T11:59:30Z', now), 'now');
  assert.equal(commentAge('2026-03-10T11:15:00Z', now), '45m');
  assert.equal(commentAge('2026-03-10T07:00:00Z', now), '5h');
  assert.equal(commentAge('2026-03-07T12:00:00Z', now), '3d');
  assert.equal(commentAge('2026-02-01T12:00:00Z', now), 'Feb 1');
  assert.equal(commentAge('2025-12-24T12:00:00Z', now), 'Dec 24, 2025');
  assert.equal(commentAge('not a date', now), '');
});

test('a failed comment read keeps the host count and offers a retry, unlike an empty conversation', () => {
  assert.deepEqual(conversationView('failed', 3), { comments: [], count: 3, failed: true, shown: true });
  assert.deepEqual(conversationView([], 3), { comments: [], count: 0, failed: false, shown: false });
  assert.equal(conversationView(null, 0).shown, true);
});
