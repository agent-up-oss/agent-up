import type { TaskLabel } from './TaskQueue';

/** One team member, whether a personal access token is stored for them, and which host it talks to. */
export type TaskSourceIdentity = {
  workspaceId: string;
  displayName: string;
  initials: string;
  moduleId?: string | null;
  connected: boolean;
  detail: string;
  endpointUrl?: string | null;
};

/** The forge connections. The token is never in this document. */
export type TaskSource = {
  identities: TaskSourceIdentity[];
};

/** A team member a client can draw as a round banner. */
export type TaskSourceMember = {
  workspaceId: string;
  displayName: string;
  initials: string;
};

/** A repository any stored token can see, and the team members whose tokens can see it. */
export type TaskSourceRepository = {
  moduleId: string;
  owner: string;
  name: string;
  members?: TaskSourceMember[];
};

/** One kind of review inferred from a pull request. */
export type TaskSourceReview = {
  kind: string;
  standing: string;
  login?: string | null;
  verdict?: string | null;
};

/** One issue hanging off an epic, open or already closed. */
export type TaskSourceTicket = {
  id: string;
  number: number;
  title: string;
  url: string;
  body?: string | null;
  assigneeLogin?: string | null;
  state?: string | null;
};

/** An open epic or milestone on the Tasks board's Epics tab. */
export type TaskSourceEpic = {
  id: string;
  number: number;
  title: string;
  url: string;
  openTickets: number;
  closedTickets: number;
  kind?: string;
  body?: string;
  /** The issues hanging off this epic, once the board has read them. */
  tickets?: TaskSourceTicket[];
};

/** An open pull request and the reviews the Server inferred from it. */
export type TaskSourcePull = {
  id: string;
  number: number;
  title: string;
  url: string;
  reviews: TaskSourceReview[];
  /** The pull request's description, as the host holds it. */
  body?: string | null;
  labels?: TaskLabel[] | null;
  author?: string | null;
  comments?: number;
};

/**
 * The initials a round member banner shows when there is no portrait: two words give the first
 * letter of each, and a single word its first letter.
 */
export function memberInitials(name: string): string {
  const parts = String(name ?? '').split(/[\s\-_]+/).filter(Boolean);
  // The first code point, not the first UTF-16 unit, so a name outside the BMP keeps its letter.
  const first = (part: string | undefined) => (part ? Array.from(part)[0]! : '').toUpperCase();
  return parts.length >= 2 ? first(parts[0]) + first(parts[1]) : first(parts[0]);
}

/** The id a repository row carries, so opening it names the host and the repository. */
export function repositoryId(repository: TaskSourceRepository): string {
  return `${repository.moduleId}/${repository.owner}/${repository.name}`;
}

/** The host a repository row names under its owner and name. */
export function forgeHostLabel(moduleId: string): string {
  return moduleId === 'forgejo' ? 'Forgejo' : 'GitHub';
}
