/**
 * The sign-in challenge shape comes from the shared module so mobile and the installable web
 * client agree on it, and so the transport stays the only thing either of them branches on.
 */
import type { AgentLoginChallenge, AgentLoginTransport } from '@agent-up/agent-auth';

// The capability module id the Server lists an agent by. It was an enum of the three
// first-party agents; 'kind' now means the capability kind, which this is not.
export type AgentId = string;
export type AgentUnavailability = 'capabilityNotEnabled' | 'executableNotFound' | 'softwareNotFound' | 'settingsRequired';
export type AgentDescriptor = {
  agent: AgentId;
  available: boolean;
  displayName: string;
  unavailability?: AgentUnavailability | null;
  detail?: string | null;
  remedy?: string | null;
};
export type AgentAuthMethod = { id: string; name: string; description: string | null };
export type AgentSessionSummary = { sessionId: string; agent: AgentId; description: string; branch: string; lastUsedAt: string };
export type { AgentLoginChallenge, AgentLoginTransport };
export type AgentLoopStatus = {
  active: boolean;
  phase: string;
  taskId?: string | null;
  taskNumber?: number | null;
  taskTitle?: string | null;
  terminal?: string | null;
  stopReason?: string | null;
  blockReason?: string | null;
  permissionRuleIds?: string[];
};
/**
 * What a workspace's agent is for. The Server stores one role per workspace and sends it with the
 * session; the trigger and termination pair is what distinguishes a builder from a reviewer, so a
 * client reads the role kind from those rather than from any label.
 */
export type AgentRole = {
  prompt: string;
  tools: string[];
  trigger: string;
  termination: string;
  /** Which review this role supplies: 'Dev', 'Pm', or 'None'. */
  review?: string | null;
};
export type AutonomyPrecondition = {
  id: string;
  satisfied: boolean;
  remedy?: string | null;
};
export type ServerAutonomy = {
  enabled: boolean;
  preconditions: AutonomyPrecondition[];
};
export type PermissionRuleKind = 'WorktreeRead' | 'WorktreeWrite' | 'Execute' | 'Network';
export type PermissionRule = {
  id: string;
  kind: PermissionRuleKind;
  allow: boolean;
  scope?: string | null;
};
export type PermissionPolicy = { rules: PermissionRule[] };
export type AgentSession = {
  workspaceId: string;
  agent: AgentId | null;
  state: string;
  sessionId: string | null;
  error: string | null;
  agents: AgentDescriptor[];
  authMethods?: AgentAuthMethod[];
  loginChallenge?: AgentLoginChallenge | null;
  sessions?: AgentSessionSummary[];
  boundAgent?: AgentId | null;
  loop?: AgentLoopStatus | null;
  role?: AgentRole | null;
};
export type AgentEvent = { sequence: number; type: string; payload: unknown; timestamp: string };
export type AgentPermissionOption = { optionId: string; name: string; kind?: string };
export type AgentPermission = {
  requestId: string;
  title: string;
  detail?: string;
  toolKind?: string;
  locations: string[];
  options: AgentPermissionOption[];
};
export type TranscriptRole = 'user' | 'agent' | 'thought' | 'tool' | 'plan';
export type TranscriptItem = {
  id: string;
  role: TranscriptRole;
  text: string;
  title?: string;
  toolCallId?: string;
  status?: string;
  locations?: string[];
  entries?: { content: string; status: string }[];
  /** The ACP tool kind, the call's input as JSON, and its latest output, for a tool row. */
  toolKind?: string;
  rawInput?: string;
  output?: string;
  /** The tool's name from its first update; later updates may retitle the call with a path. */
  name?: string;
  rawOutput?: string;
  unifiedDiff?: string;
  diffPath?: string;
  diffOldText?: string;
  diffNewText?: string;
  /** When the Server recorded the item's first and last event, as ISO timestamps. */
  startedAt?: string;
  endedAt?: string;
  /** The last item of a turn: what follows belongs to the next turn, even with no prompt between. */
  turnEnd?: boolean;
};
export type SessionContext = { title?: string; mode?: string; usage?: string; compacting?: boolean; /** The attempt the agent waits for after a model error. */ retrying?: number };
export type AgentActivityKind = 'idle' | 'ready' | 'thinking' | 'writing' | 'tool' | 'plan' | 'permission' | 'auth' | 'running' | 'compacting' | 'stopped' | 'error';
export type AgentActivity = { kind: AgentActivityKind; label: string };
