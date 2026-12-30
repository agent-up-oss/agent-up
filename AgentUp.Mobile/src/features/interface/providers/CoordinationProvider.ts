import { jsonBody, requestServerJson, type ServerSession } from '@/features/servers/providers/ServerRequestProvider';

export type Coordination = {
  id: string;
  goal: string;
  phase: string;
  detail?: string;
  steps: { workspaceId: string; name: string; task: string; reply?: string }[];
};

export function coordination(server: ServerSession, action?: { goal: string } | { cancel: string }, request = fetch) {
  const path = '/api/coordination';
  return requestServerJson<{ run: Coordination | null }>(server,
    action && 'cancel' in action ? path + '/' + encodeURIComponent(action.cancel) : path,
    !action ? undefined : 'goal' in action ? jsonBody(action) : { method: 'DELETE' }, undefined, request);
}
