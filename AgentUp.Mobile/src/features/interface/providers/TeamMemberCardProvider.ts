import { repositoryLabel, type QueuedTask } from '../models/TaskQueue';
import { memberInitials } from '../models/TaskSource';
import type { TeamMemberKind, TeamStanding } from '../models/TeamStanding';

/** One member on the phone's Team page, in the shape the scene's member card repeats. */
export type TeamMemberCard = {
  id: string;
  /** `open-member-task` when the card links the task the member holds; the card itself always opens the member. */
  action?: string;
  /** The status dot's tone, or none for a member at rest. */
  state?: string;
  text: Record<string, string>;
  parts: string[];
};

const kindLabel: Record<TeamMemberKind, string> = {
  Author: 'Author',
  DevReviewer: 'Dev reviewer',
  PmReviewer: 'PM reviewer',
  EpicManager: 'Epic manager',
};

const healthy = 'au-status-dot--healthy';
const warning = 'au-status-dot--warning';
const danger = 'au-status-dot--danger';
const info = 'au-status-dot--info';

/**
 * What the member is, from the kind the Server holds; a Server that did not answer is read from the
 * review the member's role supplies, and an author otherwise.
 */
export function memberKindOf(standing: TeamStanding): TeamMemberKind {
  if (standing.memberKind) return standing.memberKind;
  if (standing.reviews === 'dev') return 'DevReviewer';
  if (standing.reviews === 'pm') return 'PmReviewer';
  return 'Author';
}

/**
 * The task a member holds. An author holds the task it implements; an epic manager holds the epic
 * its loop is on; a reviewer holds the review it keeps for every revision, until the task is approved.
 */
export function heldTask(standing: TeamStanding, tasks: QueuedTask[]): QueuedTask | null {
  const id = standing.workspaceId;
  const kind = memberKindOf(standing);
  if (kind === 'Author') return tasks.find(task => task.heldByWorkspaceId === id) ?? null;
  if (kind === 'EpicManager') {
    const held = tasks.find(task => task.heldByWorkspaceId === id) ?? null;
    if (held) return held;
    if (standing.taskNumber == null) return null;
    return {
      id: `M-${standing.taskNumber}`,
      number: standing.taskNumber,
      title: standing.taskTitle ?? '',
      owner: '',
      repository: '',
      url: '',
      targetWorkspaceId: null,
      heldByWorkspaceId: id,
    };
  }
  const keeps = (task: QueuedTask) =>
    (kind === 'DevReviewer' ? task.devReviewerWorkspaceId : task.pmReviewerWorkspaceId) === id;
  return tasks.find(task => keeps(task) && task.stage !== 'approved')
    ?? tasks.find(task => task.heldByWorkspaceId === id)
    ?? null;
}

/**
 * Where a member stands, in the words of what it is. An error or a wait for you outranks the task,
 * because that is what the reader has to act on; otherwise an author reads its task's stage and a
 * reviewer its own verdict on the open revision, or that it is still reviewing (dev) or trying the
 * revision (PM).
 */
export function memberStatus(standing: TeamStanding, task: QueuedTask | null): { label: string; tone?: string } {
  if (standing.kind === 'halted') return { label: 'Error', tone: danger };
  if (standing.kind === 'waiting') return { label: 'Waiting', tone: warning };
  const kind = memberKindOf(standing);
  if (task && kind === 'Author') {
    switch (task.stage) {
      case 'inReview': return { label: 'In review', tone: info };
      case 'changesRequested': return { label: 'Changes requested', tone: warning };
      case 'approved': return { label: 'Approved', tone: healthy };
      default: return { label: 'Implementing', tone: healthy };
    }
  }
  if (task) {
    const revision = task.proposal?.revision ?? null;
    const own = (task.reviews ?? []).find(review =>
      review.workspaceId === standing.workspaceId && (revision === null || review.revision === revision));
    if (own?.verdict === 'approve') return { label: 'Approved', tone: healthy };
    if (own?.verdict === 'requestChanges') return { label: 'Changes requested', tone: warning };
    if (kind === 'EpicManager') return { label: 'Assessing', tone: healthy };
    return { label: kind === 'PmReviewer' ? 'Testing' : 'Reviewing', tone: healthy };
  }
  if (standing.kind === 'working') return { label: 'Working', tone: healthy };
  return { label: 'Idle' };
}

/** The team as the phone's Team page lists it: one card per member, in the order the team reads. */
export function teamMemberCards(team: TeamStanding[], tasks: QueuedTask[]): TeamMemberCard[] {
  return team.map(standing => {
    const task = heldTask(standing, tasks);
    const status = memberStatus(standing, task);
    const text: Record<string, string> = {
      name: standing.displayName,
      initials: memberInitials(standing.displayName),
      kind: kindLabel[memberKindOf(standing)],
      status: status.label,
    };
    const parts: string[] = [];
    const chip = heldWorkChip(standing, tasks);
    if (chip) {
      parts.push('task');
      text.repo = chip.repo;
      text.task = chip.task;
    }
    return {
      id: standing.workspaceId,
      action: task ? 'open-member-task' : undefined,
      state: status.tone,
      text,
      parts,
    };
  });
}

/** The pill a member card and the Apps workspace both show for the work in hand. */
export function heldWorkChip(
  standing: TeamStanding,
  tasks: QueuedTask[],
): { repo: string; task: string } | null {
  const task = heldTask(standing, tasks);
  if (!task) return null;
  return {
    repo: memberKindOf(standing) === 'EpicManager' ? 'Epic' : repositoryLabel(task),
    task: `#${task.number}`,
  };
}

/** Where a member card's task link leads, and which Tasks tab opens it. */
export type MemberWorkTarget = {
  repository: { moduleId: string; owner: string; name: string };
  taskId: string;
  tab: 'issues' | 'epics';
};

/**
 * Where a member card's task link leads: the repository the held task belongs to, as the task
 * source lists it, and the task on its board. An epic manager opens the linked epic on Epics.
 * Null when the member holds nothing or no stored token can read that repository, since the task
 * page reads it from there.
 */
export function memberTaskTarget(
  standing: TeamStanding,
  tasks: QueuedTask[],
  repositories: { moduleId: string; owner: string; name: string }[],
  epics: { id: string; number: number; owner?: string; repository?: string }[] = [],
): MemberWorkTarget | null {
  if (memberKindOf(standing) === 'EpicManager' && standing.taskNumber != null) {
    const epic = epics.find(item => item.number === standing.taskNumber);
    const repository = (epic && repositories.find(item =>
      item.owner.toLowerCase() === (epic.owner ?? '').toLowerCase()
      && item.name.toLowerCase() === (epic.repository ?? '').toLowerCase()))
      ?? repositories[0];
    if (!repository) return null;
    return {
      repository: { moduleId: repository.moduleId, owner: repository.owner, name: repository.name },
      taskId: epic?.id ?? `M-${standing.taskNumber}`,
      tab: 'epics',
    };
  }
  const task = heldTask(standing, tasks);
  if (!task) return null;
  const repository = repositories.find(item =>
    item.owner.toLowerCase() === task.owner.toLowerCase() && item.name.toLowerCase() === task.repository.toLowerCase());
  return repository
    ? { repository: { moduleId: repository.moduleId, owner: repository.owner, name: repository.name }, taskId: task.id, tab: 'issues' }
    : null;
}
