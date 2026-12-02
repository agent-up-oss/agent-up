import { reviewsOthersWork, type ReviewSlot, type TeamStanding, type TeamStandingKind } from '../models/TeamStanding';

/** The Bridge's state branches, plus the queue, from one list of standings. */
export type TeamTriage = {
  /** Everyone. The Team page draws from this; the Bridge graph shows each agent once instead. */
  team: TeamStanding[];
  waiting: TeamStanding[];
  halted: TeamStanding[];
  /** The rest of the team: running or idle, and needing nothing from you. */
  settled: TeamStanding[];
  /** Of the settled, the ones actually doing something. */
  working: TeamStanding[];
  /** Of the settled, the ones with nothing in hand. */
  idle: TeamStanding[];
  tasks: TaskGroup[];
  headline: string;
};

/**
 * What the whole Server amounts to, counted across every workspace it holds.
 *
 * Everything here is counted from standings the Server already answered, so the bridge says what
 * is true of the fleet without a read of its own. A count is a number rather than a sentence: the
 * board is read at a glance, and a glance has no time for prose.
 */
export type FleetSummary = {
  agents: number;
  working: number;
  waiting: number;
  halted: number;
  idle: number;
  /** Agents holding a task right now, which is not the same as agents that are busy. */
  holding: number;
  proposals: number;
  checksFailed: number;
  checksRunning: number;
  unresolvedThreads: number;
};

/** One stable branch of the Bridge graph, present even when no agent occupies it. */
export type AgentStateLane = {
  kind: TeamStandingKind;
  label: string;
  description: string;
  glyph: string;
  members: TeamStanding[];
  emptyLabel: string;
};

/**
 * The complete fleet as four graph branches. Stable branches keep the state model readable on a
 * quiet Server, and filtering from one list guarantees an agent cannot appear on two branches.
 */
export function stateLanes(standings: TeamStanding[]): AgentStateLane[] {
  const lane = (
    kind: TeamStandingKind,
    label: string,
    description: string,
    glyph: string,
    emptyLabel: string,
  ): AgentStateLane => ({
    kind,
    label,
    description,
    glyph,
    members: standings.filter(standing => standing.kind === kind),
    emptyLabel,
  });

  return [
    lane('waiting', 'Waiting', 'Needs your decision', '◆', 'No decisions waiting'),
    lane('halted', 'Halted', 'Needs recovery', '▲', 'No stopped agents'),
    lane('working', 'Working', 'Moving work forward', '●', 'No active work'),
    lane('idle', 'Idle', 'Ready for work', '○', 'No agents standing by'),
  ];
}

export function fleet(standings: TeamStanding[]): FleetSummary {
  const of = (kind: TeamStandingKind) => standings.filter(standing => standing.kind === kind).length;
  const total = (pick: (standing: TeamStanding) => number) =>
    standings.reduce((count, standing) => count + pick(standing), 0);

  return {
    agents: standings.length,
    working: of('working'),
    waiting: of('waiting'),
    halted: of('halted'),
    idle: of('idle'),
    holding: standings.filter(standing => standing.taskNumber !== null).length,
    proposals: standings.filter(standing => standing.forge.proposalNumber !== null).length,
    checksFailed: total(standing => standing.forge.checksFailed),
    checksRunning: total(standing => standing.forge.checksRunning),
    unresolvedThreads: total(standing => standing.forge.unresolvedThreads),
  };
}

/**
 * One task in the queue, with everyone on it. A task is not one agent's: an author builds it and
 * the reviewers read what they built, so an issue with three agents on it is one row naming three
 * people, not three rows naming the same issue.
 */
export type TaskGroup = {
  number: number;
  label: string;
  kind: TeamStandingKind;
  agents: TeamStanding[];
};

export function triage(standings: TeamStanding[]): TeamTriage {
  const waiting = standings.filter(standing => standing.kind === 'waiting');
  const halted = standings.filter(standing => standing.kind === 'halted');
  return {
    team: standings,
    waiting,
    halted,
    settled: standings.filter(standing => standing.kind !== 'waiting' && standing.kind !== 'halted'),
    working: standings.filter(standing => standing.kind === 'working'),
    idle: standings.filter(standing => standing.kind === 'idle'),
    tasks: queue(standings),
    headline: `${standings.length} ${plural(standings.length, 'agent')} · ${waiting.length} waiting on you · ${halted.length} halted`,
  };
}

/**
 * The queue: one row per task, most urgent first, with every agent on that task. An issue three
 * agents hold is one piece of work, not three.
 */
export function queue(standings: TeamStanding[]): TaskGroup[] {
  const byTask = new Map<number, TeamStanding[]>();
  for (const standing of standings) {
    if (standing.taskNumber === null) continue;
    const held = byTask.get(standing.taskNumber) ?? [];
    held.push(standing);
    byTask.set(standing.taskNumber, held);
  }
  return [...byTask.entries()]
    .map(([number, agents]) => ({ number, label: taskGroupLabel(number, agents), kind: taskKind(agents), agents }))
    .sort((left, right) => urgency(left.kind) - urgency(right.kind) || left.number - right.number);
}

function taskGroupLabel(number: number, agents: TeamStanding[]): string {
  const title = agents.map(agent => agent.taskTitle).find(name => !!name);
  return title ? `#${number} · ${title}` : `#${number}`;
}

/**
 * Where the task stands, which is the most urgent thing any of its agents needs. A task with one
 * agent at a gate needs you, whatever the others are doing.
 */
function taskKind(agents: TeamStanding[]): TeamStandingKind {
  return [...agents].sort((left, right) => urgency(left.kind) - urgency(right.kind))[0]?.kind ?? 'idle';
}

/** How soon a standing needs somebody; lower comes first in the queue. */
function urgency(kind: TeamStandingKind): number {
  if (kind === 'waiting') return 0;
  if (kind === 'halted') return 1;
  return kind === 'working' ? 2 : 3;
}

export function stateLabel(kind: TeamStandingKind): string {
  if (kind === 'waiting') return '◆ gate open';
  if (kind === 'halted') return '▲ halted';
  if (kind === 'working') return '● working';
  return '○ idle';
}

/** What this agent is for, in one word, or null while no role is configured. */
export function roleLabel(standing: TeamStanding): string | null {
  if (standing.role === 'developer') return 'Developer';
  if (standing.role === 'reviewer') return 'Reviewer';
  if (standing.role === 'epicManager') return 'Epic manager';
  if (standing.role === 'other') return 'Custom role';
  return null;
}

/** The account as a host writes it, which is how a reviewer will see it on a thread. */
export function identityHandle(standing: TeamStanding): string | null {
  if (!standing.identity) return null;
  return standing.identity.login.startsWith('@') ? standing.identity.login : `@${standing.identity.login}`;
}

/**
 * Who this agent is, under their name: what they are for, which account they act as, and which
 * model drives them. Each part is dropped when the Server did not report it, so the line never
 * pads itself out with placeholders.
 *
 * The workspace's own lifecycle state is not one of these parts. It says whether Agent-Up has the
 * workspace running, which is not what the agent is doing: a running workspace whose agent is idle
 * would read "Running" here and "idle" on the status line underneath, and the row would be
 * claiming both at once. What the agent is doing is `kind`, which `stateLabel` reports.
 */
export function whoIs(standing: TeamStanding): string {
  return [roleLabel(standing), identityHandle(standing), standing.agent]
    .filter((part): part is string => !!part)
    .join(' · ');
}

export function taskLabel(standing: TeamStanding): string | null {
  if (standing.taskNumber === null) return null;
  return standing.taskTitle ? `#${standing.taskNumber} · ${standing.taskTitle}` : `#${standing.taskNumber}`;
}

/**
 * What this agent is doing, in their own terms. A reviewer never works on an issue — the branch is
 * somebody else's and the only thing they produce is a review — so saying they are "working on" it
 * would claim work that is not theirs.
 */
export function headlineFor(standing: TeamStanding): string {
  const reviews = reviewsOthersWork(standing);
  const task = standing.taskNumber === null ? '' : `${reviews ? ' ' : ' on '}#${standing.taskNumber}`;
  const verb = reviews ? 'reviewing' : 'working';
  if (standing.kind === 'waiting') {
    return `${standing.displayName} is waiting on you${standing.taskNumber === null ? '' : ` on #${standing.taskNumber}`}`;
  }
  if (standing.kind === 'halted') return `${standing.displayName} stopped ${verb}${task}`;
  if (standing.kind === 'working') return `${standing.displayName} is ${verb}${task}`;
  return `${standing.displayName} has nothing in hand`;
}

/**
 * Whether the proposal is worth naming next to the task. A proposal opened for the task it is
 * listed under repeats it word for word; one opened under a different number does not.
 */
export function showProposalBesideTask(standing: TeamStanding): boolean {
  if (!standing.forge.proposalNumber) return false;
  return standing.forge.proposalNumber !== String(standing.taskNumber ?? '');
}

export function threadSummary(standing: TeamStanding): string {
  const count = standing.forge.unresolvedThreads;
  return count === 1 ? '1 unresolved review thread' : `${count} unresolved review threads`;
}

function plural(count: number, word: string): string {
  return count === 1 ? word : `${word}s`;
}

/**
 * How the checks stand, as "(passed/total)". The dot beside it carries the verdict, so the numbers
 * only have to say how much of the run is accounted for.
 */
export function checksCount(standing: TeamStanding): string {
  return `(${standing.forge.checksPassed}/${standing.forge.checksTotal})`;
}

/** One review slot as it is drawn: a mark, or a dash while nobody has filled it. */
export function slotGlyph(slot: ReviewSlot): string {
  if (slot.mark === 'approved') return '\u2713';
  if (slot.mark === 'warning') return '!';
  if (slot.mark === 'blocked') return '\u2717';
  return '\u2013';
}

/**
 * True while this agent holds a proposal of its own. A reviewer has one on its branch too, but it
 * belongs to whoever opened it, so the row would report somebody else's standing.
 */
export function hasStatusRow(standing: TeamStanding): boolean {
  return !!standing.forge.proposalNumber && !reviewsOthersWork(standing);
}
