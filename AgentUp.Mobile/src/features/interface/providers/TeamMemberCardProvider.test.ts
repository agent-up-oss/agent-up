import assert from 'node:assert/strict';
import test from 'node:test';
import type { QueuedTask } from '../models/TaskQueue';
import type { TeamStanding } from '../models/TeamStanding';
import { heldTask, memberKindOf, memberStatus, memberTaskTarget, teamMemberCards } from './TeamMemberCardProvider';

function member(patch: Partial<TeamStanding> & Pick<TeamStanding, 'workspaceId' | 'displayName'>): TeamStanding {
  return {
    branch: 'main',
    state: 'Running',
    agent: null,
    kind: 'idle',
    taskNumber: null,
    taskTitle: null,
    reason: null,
    diagnosticCode: null,
    permissionRuleIds: [],
    forge: {
      availability: 'ready', proposalNumber: null, proposalTitle: null, proposalUrl: null, checksPassed: 0, checksFailed: 0,
      checksRunning: 0, unresolvedThreads: 0, mergeState: null, detail: null, checksSkipped: 0, checksTotal: 0, checks: 'none', verdicts: [],
    },
    role: 'none',
    roleTools: [],
    identity: null,
    reviews: null,
    slots: [],
    memberKind: 'Author',
    ...patch,
  };
}

function task(patch: Partial<QueuedTask> & Pick<QueuedTask, 'id' | 'number'>): QueuedTask {
  return { owner: 'example', repository: 'web', title: 'Task', url: '', targetWorkspaceId: null, heldByWorkspaceId: null, ...patch };
}

test('a member is the kind the Server holds, or the review its role supplies when the read failed', () => {
  assert.equal(memberKindOf(member({ workspaceId: 'a', displayName: 'A', memberKind: 'PmReviewer' })), 'PmReviewer');
  assert.equal(memberKindOf(member({ workspaceId: 'a', displayName: 'A', memberKind: 'EpicManager' })), 'EpicManager');
  assert.equal(memberKindOf(member({ workspaceId: 'a', displayName: 'A', memberKind: null, reviews: 'dev' })), 'DevReviewer');
  assert.equal(memberKindOf(member({ workspaceId: 'a', displayName: 'A', memberKind: null, reviews: 'pm' })), 'PmReviewer');
  assert.equal(memberKindOf(member({ workspaceId: 'a', displayName: 'A', memberKind: null })), 'Author');
});

test('an author holds the task it carries and a reviewer the review it keeps until approval', () => {
  const tasks = [
    task({ id: 'I-1', number: 1, heldByWorkspaceId: 'bob', devReviewerWorkspaceId: 'hector', stage: 'approved' }),
    task({ id: 'I-2', number: 2, heldByWorkspaceId: 'frank', devReviewerWorkspaceId: 'hector', pmReviewerWorkspaceId: 'lucy', stage: 'inReview' }),
  ];
  assert.equal(heldTask(member({ workspaceId: 'bob', displayName: 'Bob' }), tasks)?.id, 'I-1');
  assert.equal(heldTask(member({ workspaceId: 'hector', displayName: 'Hector', memberKind: 'DevReviewer' }), tasks)?.id, 'I-2');
  assert.equal(heldTask(member({ workspaceId: 'lucy', displayName: 'Lucy', memberKind: 'PmReviewer' }), tasks)?.id, 'I-2');
  assert.equal(heldTask(member({ workspaceId: 'mia', displayName: 'Mia', memberKind: 'EpicManager' }), tasks), null);
  assert.equal(heldTask(member({
    workspaceId: 'mia',
    displayName: 'Mia',
    memberKind: 'EpicManager',
    taskNumber: 1,
    taskTitle: 'Checkout that never forgets',
  }), tasks)?.id, 'M-1');
});

test('an author reads its task stage, and an error or a wait outranks it', () => {
  const bob = member({ workspaceId: 'bob', displayName: 'Bob', kind: 'working' });
  assert.deepEqual(memberStatus(bob, task({ id: 'I-1', number: 1, stage: 'implementing' })), { label: 'Implementing', tone: 'au-status-dot--healthy' });
  assert.equal(memberStatus(bob, task({ id: 'I-1', number: 1, stage: 'inReview' })).label, 'In review');
  assert.equal(memberStatus(bob, task({ id: 'I-1', number: 1, stage: 'changesRequested' })).label, 'Changes requested');
  assert.equal(memberStatus(bob, task({ id: 'I-1', number: 1, stage: 'approved' })).label, 'Approved');
  assert.deepEqual(memberStatus({ ...bob, kind: 'halted' }, task({ id: 'I-1', number: 1 })), { label: 'Error', tone: 'au-status-dot--danger' });
  assert.deepEqual(memberStatus({ ...bob, kind: 'waiting' }, null), { label: 'Waiting', tone: 'au-status-dot--warning' });
  assert.deepEqual(memberStatus(bob, null), { label: 'Working', tone: 'au-status-dot--healthy' });
  assert.deepEqual(memberStatus({ ...bob, kind: 'idle' }, null), { label: 'Idle' });
});

test('a reviewer reads its own verdict on the open revision, or that it is reviewing or testing', () => {
  const hector = member({ workspaceId: 'hector', displayName: 'Hector', memberKind: 'DevReviewer', kind: 'working' });
  const lucy = member({ workspaceId: 'lucy', displayName: 'Lucy', memberKind: 'PmReviewer', kind: 'working' });
  const proposal = { number: '9', url: '', branch: 'b', baseBranch: 'main', revision: 2 };
  const reviewed = task({ id: 'I-2', number: 2, proposal, reviews: [
    { workspaceId: 'hector', verdict: 'requestChanges', revision: 1, body: '' },
    { workspaceId: 'hector', verdict: 'approve', revision: 2, body: '' },
  ] });
  assert.equal(memberStatus(hector, reviewed).label, 'Approved');
  assert.equal(memberStatus(hector, task({ id: 'I-3', number: 3, proposal, reviews: [{ workspaceId: 'hector', verdict: 'requestChanges', revision: 1, body: '' }] })).label, 'Reviewing');
  assert.equal(memberStatus(lucy, task({ id: 'I-3', number: 3, proposal })).label, 'Testing');
});

test('a card names the member, its kind and status, and links the task it holds', () => {
  const cards = teamMemberCards([
    member({ workspaceId: 'bob', displayName: 'Bob Builder', kind: 'working' }),
    member({
      workspaceId: 'mia',
      displayName: 'Mia',
      memberKind: 'EpicManager',
      kind: 'working',
      taskNumber: 1,
      taskTitle: 'Checkout that never forgets',
    }),
  ], [task({ id: 'I-44', number: 44, heldByWorkspaceId: 'bob', stage: 'implementing' })]);
  assert.deepEqual(cards[0], {
    id: 'bob',
    action: 'open-member-task',
    state: 'au-status-dot--healthy',
    text: { name: 'Bob Builder', initials: 'BB', kind: 'Author', status: 'Implementing', repo: 'example/web', task: '#44' },
    parts: ['task'],
  });
  assert.deepEqual(cards[1], {
    id: 'mia',
    action: 'open-member-task',
    state: 'au-status-dot--healthy',
    text: { name: 'Mia', initials: 'M', kind: 'Epic manager', status: 'Assessing', repo: 'Epic', task: '#1' },
    parts: ['task'],
  });
});

test('a task link opens the held task in the repository the task source lists', () => {
  const bob = member({ workspaceId: 'bob', displayName: 'Bob' });
  const tasks = [task({ id: 'I-44', number: 44, owner: 'Example', repository: 'Web', heldByWorkspaceId: 'bob' })];
  const repositories = [{ moduleId: 'forgejo', owner: 'example', name: 'web' }];

  assert.deepEqual(memberTaskTarget(bob, tasks, repositories), { repository: repositories[0], taskId: 'I-44', tab: 'issues' });
  assert.equal(memberTaskTarget(bob, tasks, []), null);
  assert.equal(memberTaskTarget(member({ workspaceId: 'mia', displayName: 'Mia', memberKind: 'EpicManager' }), tasks, repositories), null);
  assert.deepEqual(memberTaskTarget(
    member({ workspaceId: 'mia', displayName: 'Mia', memberKind: 'EpicManager', taskNumber: 1 }),
    tasks,
    repositories,
    [{ id: 'M-1', number: 1, owner: 'example', repository: 'web' }],
  ), { repository: repositories[0], taskId: 'M-1', tab: 'epics' });
});
