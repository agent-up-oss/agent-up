import { jsonBody, requestServerJson, type ServerSession } from '@/features/servers/providers/ServerRequestProvider';
import type { OfferedIssue, TaskComment } from '../models/TaskQueue';
import type { TaskSource, TaskSourceEpic, TaskSourcePull, TaskSourceRepository, TaskSourceTicket } from '../models/TaskSource';

/** The forge connections, without their tokens. */
export async function readTaskSource(
  server: ServerSession,
  request: typeof fetch = fetch,
): Promise<TaskSource | null> {
  return await requestServerJson<TaskSource>(server, '/api/task-source', undefined, undefined, request);
}

/** Stores a personal access token and host URL for one team member. The Server checks them and does not return the token. */
export async function saveTaskSourceToken(
  server: ServerSession,
  workspaceId: string,
  moduleId: string,
  endpointUrl: string,
  token: string,
  request: typeof fetch = fetch,
): Promise<TaskSource | null> {
  return await requestServerJson<TaskSource>(
    server,
    '/api/task-source',
    { ...jsonBody({ workspaceId, moduleId, endpointUrl, token }), method: 'PUT' },
    undefined,
    request,
  );
}

/** Forgets the token stored for one team member. */
export async function forgetTaskSource(
  server: ServerSession,
  workspaceId: string,
  request: typeof fetch = fetch,
): Promise<TaskSource | null> {
  return await requestServerJson<TaskSource>(
    server,
    `/api/task-source/${encodeURIComponent(workspaceId)}`,
    { method: 'DELETE' },
    undefined,
    request,
  );
}

/** Every repository the stored tokens can see. */
export async function readRepositories(
  server: ServerSession,
  request: typeof fetch = fetch,
): Promise<TaskSourceRepository[]> {
  return (await requestServerJson<TaskSourceRepository[]>(
    server,
    '/api/task-source/repositories',
    undefined,
    undefined,
    request,
  )) ?? [];
}

/** The open issues of one repository. */
export async function readRepositoryIssues(
  server: ServerSession,
  moduleId: string,
  owner: string,
  repository: string,
  request: typeof fetch = fetch,
): Promise<OfferedIssue[]> {
  const query = new URLSearchParams({ moduleId, owner, repository });
  return (await requestServerJson<OfferedIssue[]>(
    server,
    `/api/task-source/issues?${query}`,
    undefined,
    undefined,
    request,
  )) ?? [];
}

/** The conversation on one issue or pull request of a repository, oldest first. */
export async function readTaskComments(
  server: ServerSession,
  moduleId: string,
  owner: string,
  repository: string,
  number: number,
  request: typeof fetch = fetch,
): Promise<TaskComment[]> {
  const query = new URLSearchParams({ moduleId, owner, repository, number: String(number) });
  return (await requestServerJson<TaskComment[]>(
    server,
    `/api/task-source/comments?${query}`,
    undefined,
    undefined,
    request,
  )) ?? [];
}

/** The open pull requests of one repository, with the reviews inferred from them. */
export async function readRepositoryPulls(
  server: ServerSession,
  moduleId: string,
  owner: string,
  repository: string,
  request: typeof fetch = fetch,
): Promise<TaskSourcePull[]> {
  const query = new URLSearchParams({ moduleId, owner, repository });
  return (await requestServerJson<TaskSourcePull[]>(
    server,
    `/api/task-source/pulls?${query}`,
    undefined,
    undefined,
    request,
  )) ?? [];
}

/** The open epics of one repository. */
export async function readRepositoryEpics(
  server: ServerSession,
  moduleId: string,
  owner: string,
  repository: string,
  request: typeof fetch = fetch,
): Promise<TaskSourceEpic[]> {
  const query = new URLSearchParams({ moduleId, owner, repository });
  return (await requestServerJson<TaskSourceEpic[]>(
    server,
    `/api/task-source/epics?${query}`,
    undefined,
    undefined,
    request,
  )) ?? [];
}

/** The issues hanging off one epic of a named repository, open and closed. */
export async function readEpicTickets(
  server: ServerSession,
  moduleId: string,
  owner: string,
  repository: string,
  epicNumber: number,
  request: typeof fetch = fetch,
): Promise<TaskSourceTicket[]> {
  const query = new URLSearchParams({ moduleId, owner, repository });
  return (await requestServerJson<TaskSourceTicket[]>(
    server,
    `/api/task-source/epics/${epicNumber}/tickets?${query}`,
    undefined,
    undefined,
    request,
  )) ?? [];
}
