import { createContext, useContext, useMemo, type ReactNode } from 'react';

/**
 * Somewhere inside one workspace a screen can send the reader.
 *
 * The workspace screens know which of these they want; they do not know how the command center
 * around them gets there.
 */
export type WorkspacePlace =
  | { kind: 'apps' }
  | { kind: 'git' }
  | { kind: 'files' }
  | { kind: 'file'; path: string }
  | { kind: 'agents' }
  | { kind: 'settings' }
  | { kind: 'application'; name: string }
  | { kind: 'gitHistory' }
  | { kind: 'gitReview' }
  | { kind: 'agent' }
  | { kind: 'agentPolicy' }
  | { kind: 'agentCreate' };

export type WorkspaceHost = {
  /**
   * Goes somewhere else in this workspace. Replacing leaves nothing behind to go back to, which
   * is what a screen wants once its own job is done and returning to it would be wrong.
   */
  open(place: WorkspacePlace, options?: { replace?: boolean }): void;
  /** Leaves a place that was opened on top of another, back to where it came from. */
  back(fallback: WorkspacePlace): void;
};

const WorkspaceHostContext = createContext<((workspaceId: string) => WorkspaceHost) | null>(null);

/** How the screens inside it move around a workspace: the command center's member pages. */
export function WorkspaceHostProvider({
  host,
  children,
}: {
  host: (workspaceId: string) => WorkspaceHost;
  children: ReactNode;
}) {
  return <WorkspaceHostContext.Provider value={host}>{children}</WorkspaceHostContext.Provider>;
}

/** How this screen moves around the workspace it is showing. */
export function useWorkspaceHost(workspaceId: string): WorkspaceHost {
  const provided = useContext(WorkspaceHostContext);
  if (!provided) throw new Error('A workspace screen is drawn inside the command center, which hosts it.');
  return useMemo(() => provided(workspaceId), [provided, workspaceId]);
}
