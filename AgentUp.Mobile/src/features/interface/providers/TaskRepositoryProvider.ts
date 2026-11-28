import { repositoryLabel, type OfferedIssue, type QueuedTask, type TaskStage } from '../models/TaskQueue';
import type { TaskSourcePull } from '../models/TaskSource';

/** What one repository holds for the phone's Tasks page, once its issues and pull requests are read. */
export type RepositoryWork = { issues: OfferedIssue[]; pulls: TaskSourcePull[] };

/** The counts a repository card shows, as the card prints them. */
export type RepositoryCounts = { issues: string; dev: string; pm: string };

/** A count the Server has not answered yet. */
export const UNKNOWN_COUNT = '–';

/**
 * How much work one repository holds. Issues count as active / queued / open: tasks a member is on,
 * tasks waiting in the queue, and open issues nobody has picked. Each kind of review counts as
 * active / required: pull requests under that review now, and pull requests that still need it,
 * whether or not a reviewer has taken them.
 */
export function repositoryCounts(input: {
  repository: string;
  queue: QueuedTask[];
  working: QueuedTask[];
  work: RepositoryWork | undefined;
}): RepositoryCounts {
  const active = input.working.filter(task => repositoryLabel(task) === input.repository).length;
  const queued = input.queue.filter(task => repositoryLabel(task) === input.repository).length;
  if (!input.work) return { issues: `${active}/${queued}/${UNKNOWN_COUNT}`, dev: UNKNOWN_COUNT, pm: UNKNOWN_COUNT };
  const review = (kind: string) => {
    const standings = input.work!.pulls.flatMap(pull => pull.reviews.filter(item => item.kind === kind).map(item => item.standing));
    const reviewing = standings.filter(standing => standing === 'reviewing').length;
    const required = standings.filter(standing => standing === 'reviewing' || standing === 'waiting').length;
    return `${reviewing}/${required}`;
  };
  return { issues: `${active}/${queued}/${input.work.issues.length}`, dev: review('devReviewer'), pm: review('pmReviewer') };
}

/** One task opened to read: what it is, where it stands, and its description as markdown. */
export type TaskDetail = {
  title: string;
  /** Where it lives and where it stands, in one line under the title. */
  meta: string;
  /** The description as markdown. Plain text is markdown too, so it is never shown raw. */
  markdown: string;
  url: string | null;
};

const stageLabel: Record<TaskStage, string> = {
  queued: 'Queued',
  implementing: 'In progress',
  inReview: 'In review',
  changesRequested: 'Changes requested',
  approved: 'Approved',
};

/**
 * The task a row on the repository sheet stands for, read from what the board already holds. A
 * queued task's description is its issue's, when the repository's issues carry it; a review row
 * is its pull request.
 */
export function taskDetail(rowId: string, input: {
  repository: string;
  queue: QueuedTask[];
  working: QueuedTask[];
  work: RepositoryWork | undefined;
  names: Map<string, string>;
}): TaskDetail | null {
  const issues = input.work?.issues ?? [];
  const pulls = input.work?.pulls ?? [];
  const task = [...input.working, ...input.queue].find(item => item.id === rowId);
  if (task) {
    const holder = task.heldByWorkspaceId ? input.names.get(task.heldByWorkspaceId) ?? task.heldByWorkspaceId : null;
    const stage = stageLabel[task.stage ?? (task.heldByWorkspaceId ? 'implementing' : 'queued')];
    const body = issues.find(issue => issue.number === task.number)?.body;
    return {
      title: `#${task.number} · ${task.title}`,
      meta: [repositoryLabel(task), stage, holder].filter(Boolean).join(' · '),
      markdown: descriptionOf(body),
      url: task.url || null,
    };
  }
  const issue = issues.find(item => item.id === rowId);
  if (issue) {
    return {
      title: `#${issue.number} · ${issue.title}`,
      meta: [input.repository, 'Open issue', issue.assigneeLogin ? `assigned to ${issue.assigneeLogin}` : null].filter(Boolean).join(' · '),
      markdown: descriptionOf(issue.body),
      url: issue.url || null,
    };
  }
  const separator = rowId.lastIndexOf(':');
  const pull = separator > 0 ? pulls.find(item => item.id === rowId.slice(0, separator)) : undefined;
  if (pull) {
    const kind = rowId.slice(separator + 1);
    const review = pull.reviews.find(item => item.kind === kind);
    const standing = review?.standing === 'reviewing' ? 'Under review' : review?.standing === 'reviewed' ? 'Reviewed' : 'Needs a reviewer';
    return {
      title: `#${pull.number} · ${pull.title}`,
      meta: [input.repository, kind === 'pmReviewer' ? 'PM review' : 'Dev review', standing, review?.login].filter(Boolean).join(' · '),
      markdown: descriptionOf(pull.body),
      url: pull.url || null,
    };
  }
  return null;
}

function descriptionOf(body: string | null | undefined): string {
  const text = (body ?? '').trim();
  return text ? text : '_No description._';
}
