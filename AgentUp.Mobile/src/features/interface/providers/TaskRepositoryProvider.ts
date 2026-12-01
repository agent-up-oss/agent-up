import { repositoryLabel, type OfferedIssue, type QueuedTask, type TaskComment, type TaskLabel, type TaskStage } from '../models/TaskQueue';
import type { TaskSourceEpic, TaskSourcePull } from '../models/TaskSource';

/** What one repository holds for the phone's Tasks page, once its issues and pull requests are read. */
export type RepositoryWork = { issues: OfferedIssue[]; pulls: TaskSourcePull[]; epics?: TaskSourceEpic[] };

/** The counts a repository card shows, as the card prints them. */
export type RepositoryCounts = { issues: string; dev: string; pm: string; epics: string };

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
  const active = input.working.filter(task => repositoryLabel(task) === input.repository);
  const queued = input.queue.filter(task => repositoryLabel(task) === input.repository);
  if (!input.work) return { issues: `${active.length}/${queued.length}/${UNKNOWN_COUNT}`, dev: UNKNOWN_COUNT, pm: UNKNOWN_COUNT, epics: UNKNOWN_COUNT };
  // An issue someone already picked stays open on the host; it counts as active or queued, not open.
  const picked = new Set([...active, ...queued].map(task => task.number));
  const open = input.work.issues.filter(issue => !picked.has(issue.number)).length;
  const review = (kind: string) => {
    const standings = input.work!.pulls.flatMap(pull => pull.reviews.filter(item => item.kind === kind).map(item => item.standing));
    const reviewing = standings.filter(standing => standing === 'reviewing').length;
    const required = standings.filter(standing => standing === 'reviewing' || standing === 'waiting').length;
    return `${reviewing}/${required}`;
  };
  return { issues: `${active.length}/${queued.length}/${open}`, dev: review('devReviewer'), pm: review('pmReviewer'), epics: String(input.work.epics?.length ?? 0) };
}

/** One task opened to read: what it is, where it stands, and its description as markdown. */
export type TaskDetail = {
  title: string;
  /** Where it stands, in one line under the title. The sheet already names the repository. */
  meta: string;
  /** The description as markdown. Plain text is markdown too, so it is never shown raw. */
  markdown: string;
  url: string | null;
  /** The issue or pull request number its conversation is read by. */
  number: number;
  labels: TaskLabel[];
  /** Who opened it, when the host says. */
  author: string | null;
  /** How many conversation comments the host counted. */
  commentCount: number;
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
  // Tasks from every repository share the board, and ids are only unique within one.
  const task = [...input.working, ...input.queue].find(item => item.id === rowId && repositoryLabel(item) === input.repository);
  if (task) {
    const holder = task.heldByWorkspaceId ? input.names.get(task.heldByWorkspaceId) ?? task.heldByWorkspaceId : null;
    const stage = stageLabel[task.stage ?? (task.heldByWorkspaceId ? 'implementing' : 'queued')];
    const issue = issues.find(item => item.number === task.number);
    return {
      title: `#${task.number} · ${task.title}`,
      meta: [stage, holder].filter(Boolean).join(' · '),
      markdown: descriptionOf(issue?.body || task.body),
      url: task.url || null,
      ...conversation(task.number, issue),
    };
  }
  const issue = issues.find(item => item.id === rowId);
  if (issue) {
    return {
      title: `#${issue.number} · ${issue.title}`,
      meta: ['Open issue', issue.assigneeLogin].filter(Boolean).join(' · '),
      markdown: descriptionOf(issue.body),
      url: issue.url || null,
      ...conversation(issue.number, issue),
    };
  }
  const epic = (input.work?.epics ?? []).find(item => item.id === rowId);
  if (epic) {
    return {
      title: `#${epic.number} · ${epic.title}`,
      meta: `Epic · ${epic.closedTickets} closed / ${epic.openTickets} open`,
      markdown: descriptionOf(epic.body),
      url: epic.url || null,
      number: epic.number,
      labels: [],
      author: null,
      commentCount: 0,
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
      meta: [kind === 'pmReviewer' ? 'PM review' : 'Dev review', standing, review?.login].filter(Boolean).join(' · '),
      markdown: descriptionOf(pull.body),
      url: pull.url || null,
      ...conversation(pull.number, pull),
    };
  }
  return null;
}

function conversation(number: number, item: { labels?: TaskLabel[] | null; author?: string | null; comments?: number } | undefined) {
  return {
    number,
    labels: (item?.labels ?? []).filter(label => label.name),
    author: item?.author ?? null,
    commentCount: item?.comments ?? 0,
  };
}

/** How a label chip is painted from the host's colour: a tint, an edge, and text light enough to read. */
export type LabelPaint = { background: string; border: string; text: string };

/**
 * The paint for a host label on the dark canvas. The host's colour is data, so it is never used as
 * a solid fill: a translucent tint and edge keep every label readable whatever colour was picked,
 * and the text is the colour mixed halfway to white. A missing or malformed colour paints nothing,
 * and the chip keeps the neutral design-system look.
 */
export function labelPaint(color: string | null | undefined): LabelPaint | null {
  const hex = (color ?? '').replace(/^#/, '');
  if (!/^[0-9a-fA-F]{6}$/.test(hex)) return null;
  const channel = (at: number) => parseInt(hex.slice(at, at + 2), 16);
  const light = [0, 2, 4].map(at => Math.round(channel(at) + (255 - channel(at)) * 0.5).toString(16).padStart(2, '0')).join('');
  return { background: `#${hex}2e`, border: `#${hex}73`, text: `#${light}` };
}

/** Which of the eight avatar fills a person's initials pick: the same hash the scenes use. */
export function avatarHue(text: string): number {
  let hash = 0;
  for (let at = 0; at < text.length; at++) hash = (Math.imul(hash, 31) + text.charCodeAt(at)) >>> 0;
  return hash % 8;
}

/** When a comment was written, short: now, minutes, hours, days, then the date. */
export function commentAge(createdAt: string, now: Date): string {
  const at = new Date(createdAt);
  const seconds = Math.floor((now.getTime() - at.getTime()) / 1000);
  if (!Number.isFinite(seconds)) return '';
  if (seconds < 60) return 'now';
  if (seconds < 3600) return `${Math.floor(seconds / 60)}m`;
  if (seconds < 86400) return `${Math.floor(seconds / 3600)}h`;
  if (seconds < 7 * 86400) return `${Math.floor(seconds / 86400)}d`;
  const month = ['Jan', 'Feb', 'Mar', 'Apr', 'May', 'Jun', 'Jul', 'Aug', 'Sep', 'Oct', 'Nov', 'Dec'][at.getUTCMonth()];
  return at.getUTCFullYear() === now.getUTCFullYear() ? `${month} ${at.getUTCDate()}` : `${month} ${at.getUTCDate()}, ${at.getUTCFullYear()}`;
}

/** A conversation as read so far: the comments, a read that failed, or null while it is still out. */
export type CommentRead = TaskComment[] | 'failed' | null;

/**
 * What the task sheet shows of a conversation. A failed read is not an empty conversation: the
 * count the host reported stays, and the sheet offers Retry instead of hiding the section.
 */
export function conversationView(read: CommentRead, known: number) {
  const comments = Array.isArray(read) ? read : [];
  const count = Array.isArray(read) ? read.length : known;
  const failed = read === 'failed';
  return { comments, count, failed, shown: count > 0 || read === null || failed };
}

function descriptionOf(body: string | null | undefined): string {
  const text = (body ?? '').trim();
  return text ? text : '_No description._';
}
