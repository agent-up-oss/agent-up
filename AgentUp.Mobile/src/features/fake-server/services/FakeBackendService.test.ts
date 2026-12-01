import assert from 'node:assert/strict';
import test from 'node:test';
import { loadFakeServerDefinition } from '../providers/FakeServerDefinitionProvider';
import { FakeBackendService, type FakeScheduler } from './FakeBackendService';

function backend(schedule?: FakeScheduler) {
  return new FakeBackendService(loadFakeServerDefinition(), schedule);
}

function queuedBackend() {
  const queue: Array<() => void> = [];
  const service = backend((_ms, work) => {
    queue.push(work);
    return () => {
      const index = queue.indexOf(work);
      if (index >= 0) queue.splice(index, 1);
    };
  });
  return {
    service,
    step() {
      queue.shift()?.();
    },
  };
}

function json(service: FakeBackendService, method: string, path: string, body: string | null = null) {
  return JSON.parse(service.handle({ method, path, query: '', body }).body!);
}

test('authentication and entitlements do not require a password', () => {
  const service = backend();
  const status = json(service, 'GET', '/api/auth/status');
  const login = json(service, 'POST', '/api/auth/login', '{}');
  const entitlements = json(service, 'GET', '/api/entitlements');
  assert.equal(status.authenticationRequired, false);
  assert.equal(login.accessToken, 'fake-token');
  assert.equal(entitlements.edition, 'community');
});

test('lists the bundled Bob workspace', () => {
  const service = backend();
  const workspaces = json(service, 'GET', '/api/workspaces');
  // The definition lists the team in the reverse of the order a client shows them, because each
  // arriving workspace event promotes its workspace to the top. Find Bob rather than taking the
  // first entry: where he sits in the file is not what this is about.
  const bob = workspaces.find((workspace: { id: string }) => workspace.id === 'bob');
  assert.ok(bob, 'the Demo always carries Bob');
  assert.equal(bob.state, 'Running');
});

test('binding records the workspace agent', () => {
  const service = backend();
  const bound = json(service, 'PUT', '/api/workspaces/bob/agent/binding', JSON.stringify({ agent: 'codex' }));
  assert.equal(bound.boundAgent, 'codex');
  const unbound = json(service, 'DELETE', '/api/workspaces/bob/agent/binding');
  assert.equal(unbound.boundAgent, null);
});

test('an author plays the Demo agent run at its own pace and then ends the turn', () => {
  const { service, step } = queuedBackend();
  const updates: string[] = [];
  const types: string[] = [];
  const unsubscribe = service.subscribeAgent('bob', event => {
    types.push(event.type);
    const update = event.payload as { sessionUpdate?: string };
    if (update?.sessionUpdate) updates.push(update.sessionUpdate);
  });
  const result = service.handle({
    method: 'POST',
    path: '/api/workspaces/bob/agent/messages',
    query: '',
    body: JSON.stringify({ message: 'add the weekly harbor special' }),
  });
  const beforePlayback = updates.length;
  const stateWhilePlaying = json(service, 'GET', '/api/workspaces/bob/agent').state;
  for (let index = 0; index < 500 && !types.includes('prompt_result'); index += 1) step();
  unsubscribe();
  const changes = json(service, 'GET', '/api/workspaces/bob/git/changes');
  assert.equal(result.status, 204);
  assert.equal(beforePlayback, 0, 'nothing of the run arrives before its first delay');
  assert.equal(stateWhilePlaying, 'running');
  assert.equal(json(service, 'GET', '/api/workspaces/bob/agent').state, 'ready');
  assert.ok(updates.filter(update => update === 'tool_call').length >= 10, 'the run reads, edits and runs tests');
  assert.ok(updates.includes('agent_thought_chunk'));
  assert.deepEqual(types.slice(-2), ['prompt_result', 'state']);
  assert.equal(changes.fileCount, 3);
});

test('a message sent while the Demo run plays steers it instead of starting a second run', () => {
  const { service, step } = queuedBackend();
  const types: string[] = [];
  const texts: string[] = [];
  const unsubscribe = service.subscribeAgent('bob', event => {
    types.push(event.type);
    const payload = event.payload as { content?: { text?: string } };
    if (payload?.content?.text) texts.push(payload.content.text);
  });
  const send = (message: string) => service.handle({
    method: 'POST', path: '/api/workspaces/bob/agent/messages', query: '', body: JSON.stringify({ message }),
  });
  send('add the weekly harbor special');
  step();
  const steer = send('keep the price struck through');
  for (let index = 0; index < 500 && !types.includes('prompt_result'); index += 1) step();
  unsubscribe();
  assert.equal(steer.status, 204);
  assert.equal(types.filter(type => type === 'prompt_result').length, 1, 'one turn, not two');
  assert.equal(types.filter(type => type === 'user_message').length, 2);
  assert.match(texts.at(-1) ?? '', /keep the price struck through/);
});

test('application tickets serve interactive storefront HTML', () => {
  const service = backend();
  const ticket = json(service, 'POST', '/api/apps/tickets', JSON.stringify({ workspaceId: 'bob', allocatedPort: 9100 }));
  const page = service.handle({ method: 'GET', path: ticket.bootstrapPath, query: '', body: null });
  const orders = service.handle({ method: 'GET', path: '/apps/bob/orders-api', query: '', body: null });
  assert.equal(ticket.bootstrapPath, '/apps/bob/storefront');
  assert.match(page.contentType, /^text\/html/);
  assert.match(page.body ?? '', /Place order/);
  assert.match(orders.body ?? '', /Create order/);
  assert.doesNotMatch(orders.body ?? '', /bundled with the client/);
});

test('capability modules list first-party packages and toggle', () => {
  const service = backend();
  const listed = json(service, 'GET', '/api/capabilities');
  const disabled = json(service, 'POST', '/api/capabilities/disable/dotnet');
  const enabled = json(service, 'POST', '/api/capabilities/enable', JSON.stringify({ id: 'dotnet' }));
  assert.deepEqual(listed.map((item: { id: string }) => item.id), ['dotnet', 'docker', 'codex', 'cursor', 'claude', 'opencode', 'github', 'forgejo']);
  assert.equal(disabled.enabled, false);
  assert.equal(enabled.enabled, true);
  assert.equal(enabled.canRun, true);
});

test('OpenCode needs setup once enabled and is ready after its settings are saved', () => {
  const service = backend();
  const enabled = json(service, 'POST', '/api/capabilities/enable', JSON.stringify({ id: 'opencode' }));
  const blocked = json(service, 'GET', '/api/workspaces/bob/agent').agents.find((item: { agent: string }) => item.agent === 'opencode');
  const saved = service.handle({
    method: 'PUT',
    path: '/api/capabilities/opencode/settings',
    query: '',
    body: JSON.stringify({ values: { endpoint: 'http://localhost:11434', model: 'qwen2.5-coder:7b', token: 'sk-demo' } }),
  });
  const module = JSON.parse(saved.body ?? '{}');
  assert.equal(enabled.state, 'needsSetup');
  assert.equal(blocked.unavailability, 'settingsRequired');
  assert.equal(module.state, 'ready');
  assert.equal(module.settings.find((item: { key: string }) => item.key === 'token').value, null);
  assert.doesNotMatch(saved.body ?? '', /sk-demo/);
});

test('agent list follows enabled agent capabilities', () => {
  const service = backend();
  const listed = json(service, 'GET', '/api/workspaces/bob/agent');
  json(service, 'POST', '/api/capabilities/disable/claude');
  const afterDisable = json(service, 'GET', '/api/workspaces/bob/agent');
  const rejected = service.handle({
    method: 'POST',
    path: '/api/workspaces/bob/agent',
    query: '',
    body: JSON.stringify({ agent: 'claude' }),
  });
  json(service, 'POST', '/api/capabilities/enable', JSON.stringify({ id: 'claude' }));
  const scheduled = json(service, 'POST', '/api/workspaces/bob/agent', JSON.stringify({ agent: 'claude' }));
  assert.deepEqual(listed.agents.map((item: { agent: string }) => item.agent), ['codex', 'cursor', 'claude', 'opencode']);
  const disabled = afterDisable.agents.find((item: { agent: string }) => item.agent === 'claude');
  assert.equal(disabled.available, false);
  assert.equal(disabled.unavailability, 'capabilityNotEnabled');
  assert.match(disabled.remedy, /claude/);
  assert.equal(rejected.status, 409);
  assert.equal(scheduled.agent, 'claude');
});

test('agent session exposes loop phase, task and stop reason', () => {
  const service = backend();
  const session = json(service, 'GET', '/api/workspaces/bob/agent');
  assert.equal(session.loop.phase, 'running');
  assert.equal(session.loop.taskTitle, 'Restock featured products');
  assert.equal(session.loop.stopReason, null);
  assert.equal(session.boundAgent, 'Codex');
});

test('autonomy enable then activate exposes a typed terminal', () => {
  const service = backend((_, work) => {
    work();
    return () => undefined;
  });
  const before = json(service, 'GET', '/api/autonomy');
  assert.equal(before.enabled, false);
  assert.equal(before.preconditions.map((item: { id: string }) => item.id).join(','),
    'forgeCapabilityEnabled,hostConnectionAuthorized,agentAvailable,autonomyEnabled');
  assert.equal(service.handle({ method: 'PUT', path: '/api/autonomy', query: '', body: '{"enabled":true}' }).status, 204);
  assert.equal(json(service, 'GET', '/api/autonomy').enabled, true);
  assert.equal(service.handle({
    method: 'PUT',
    path: '/api/workspaces/bob/agent/autonomy',
    query: '',
    body: '{"active":true}',
  }).status, 204);
  assert.equal(json(service, 'GET', '/api/workspaces/bob/agent/loop').terminal, 'Completed');
  service.handle({
    method: 'PUT',
    path: '/api/workspaces/bob/agent/autonomy',
    query: '',
    body: '{"active":true}',
  });
  assert.equal(service.handle({
    method: 'PUT',
    path: '/api/workspaces/bob/agent/autonomy',
    query: '',
    body: '{"active":false}',
  }).status, 204);
  assert.equal(json(service, 'GET', '/api/workspaces/bob/agent/loop').terminal, 'Cancelled');
});

test('workspace autonomy reflects the saved permission policy', () => {
  const service = backend();
  const status = () => json(service, 'GET', '/api/workspaces/bob/agent/autonomy');

  assert.equal(status().preconditions.find((item: { id: string }) => item.id === 'permissionPolicy').satisfied, false);
  assert.equal(service.handle({
    method: 'PUT', path: '/api/workspaces/bob/agent/policy', query: '',
    body: '{"rules":[{"id":"allow-execute","kind":"Execute","allow":true}]}',
  }).status, 204);
  assert.equal(status().preconditions.find((item: { id: string }) => item.id === 'permissionPolicy').satisfied, true);
  assert.equal(json(service, 'GET', '/api/workspaces/bob/agent/policy').rules.length, 1);
});

test('agent session lists current and prior saved sessions', () => {
  const session = json(backend(), 'GET', '/api/workspaces/bob/agent');
  assert.equal(session.sessions[0].sessionId, 'demo-agent');
  assert.equal(session.sessions[1].sessionId, 'demo-prior');
  assert.equal(session.sessions[1].agent, 'Claude');
});

test('resume makes the saved session current', () => {
  const service = backend();
  const resumed = json(service, 'POST', '/api/workspaces/bob/agent/sessions/demo-prior/resume', '{}');
  assert.equal(resumed.sessionId, 'demo-prior');
  assert.equal(resumed.agent, 'claude');
  assert.equal(resumed.state, 'ready');
  assert.equal(resumed.boundAgent, 'Codex');
  assert.equal(service.handle({
    method: 'POST',
    path: '/api/workspaces/bob/agent/sessions/missing/resume',
    query: '',
    body: '{}',
  }).status, 404);
});

test('resume returns not found when the workspace or path is invalid', () => {
  const service = backend();
  assert.equal(service.handle({
    method: 'POST',
    path: '/api/workspaces/missing/agent/sessions/demo-prior/resume',
    query: '',
    body: '{}',
  }).status, 404);
  assert.equal(service.handle({
    method: 'POST',
    path: '/api/workspaces/bob/agent/sessions/resume',
    query: '',
    body: '{}',
  }).status, 404);
  assert.equal(service.handle({
    method: 'POST',
    path: '/api/workspaces/bob/agent/sessions//resume',
    query: '',
    body: '{}',
  }).status, 404);
});

test('review snapshot exports the bundled workspace as HTML', () => {
  const service = backend();
  const response = service.handle({ method: 'GET', path: '/api/workspaces/bob/review-snapshot', query: '', body: null });
  assert.equal(response.status, 200);
  assert.equal(response.contentType, 'text/html; charset=utf-8');
  assert.match(response.body ?? '', /Bob/);
  assert.match(response.body ?? '', /Storefront/);
  assert.match(response.body ?? '', /Orders API/);
  assert.match(response.body ?? '', /<style>/);
  assert.match(response.body ?? '', /--au-color-canvas/);
  assert.match(response.body ?? '', /<h2>Screenshots<\/h2>/);
  assert.match(response.body ?? '', /<h2>Verification<\/h2>/);
  assert.equal(service.handle({ method: 'GET', path: '/api/workspaces/missing/review-snapshot', query: '', body: null }).status, 404);
});

test('git head commit discard and fetch mutate the demo tree', () => {
  const service = backend();
  const head = json(service, 'GET', '/api/workspaces/bob/git/head');
  const committed = json(service, 'POST', '/api/workspaces/bob/git/commit', JSON.stringify({
    files: ['apps/storefront/ProductGrid.tsx'],
    message: 'fix(storefront): featured grid',
  }));
  const afterCommit = json(service, 'GET', '/api/workspaces/bob/git/changes');
  const fetched = json(service, 'POST', '/api/workspaces/bob/git/fetch', '{}');
  assert.equal(head.branch, 'feat/44-restock');
  assert.equal(committed.succeeded, true);
  assert.equal(committed.head.ahead, 1);
  assert.equal(committed.head.behind, 1);
  assert.equal(afterCommit.fileCount, 1);
  assert.equal(fetched.head.behind, 1);
});

test('git pull integrates the incoming remote commit only once', () => {
  const service = backend();
  json(service, 'POST', '/api/workspaces/bob/git/fetch', '{}');
  json(service, 'POST', '/api/workspaces/bob/git/pull', '{}');
  const secondFetch = json(service, 'POST', '/api/workspaces/bob/git/fetch', '{}');
  const secondPull = json(service, 'POST', '/api/workspaces/bob/git/pull', '{}');
  const log = json(service, 'GET', '/api/workspaces/bob/git/log');
  assert.equal(secondFetch.head.behind, 0);
  assert.equal(secondPull.head.behind, 0);
  assert.equal(log.commits.filter((entry: { author: string }) => entry.author === 'origin').length, 1);
});

test('start walks starting checking then healthy and stop keeps apps offline', () => {
  const { service, step } = queuedBackend();
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/bob/stop', query: '', body: null }).status, 204);
  const stopped = json(service, 'GET', '/api/workspaces/bob');
  assert.equal(stopped.state, 'Stopped');
  assert.equal(stopped.healthState, undefined);
  assert.equal(stopped.applications.length, 3);
  assert.equal(stopped.applications.every((item: { state: string }) => item.state === 'Stopped'), true);

  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/bob/start', query: '', body: null }).status, 204);
  assert.equal(json(service, 'GET', '/api/workspaces/bob').state, 'Starting');
  step();
  const checking = json(service, 'GET', '/api/workspaces/bob');
  assert.equal(checking.state, 'Running');
  assert.equal(checking.healthState, 'Checking');
  step();
  const healthy = json(service, 'GET', '/api/workspaces/bob');
  assert.equal(healthy.healthState, 'Healthy');
  assert.equal(healthy.applications.length, 3);
});

test('reset restores the bundled workspaces after a clone', () => {
  const service = backend();
  const bundled = json(service, 'GET', '/api/workspaces').length;
  service.handle({
    method: 'POST',
    path: '/api/source-clones',
    query: '',
    body: JSON.stringify({ repository: 'https://git.example/widgets.git' }),
  });
  assert.equal(json(service, 'GET', '/api/workspaces').length, bundled + 1);
  service.reset();
  assert.equal(json(service, 'GET', '/api/workspaces').length, bundled);
});

test('git discard branch and checkout mutate the demo tree', () => {
  const service = backend();
  const discarded = json(service, 'POST', '/api/workspaces/bob/git/discard', JSON.stringify({
    files: ['apps/api/orders.ts'],
  }));
  const created = json(service, 'POST', '/api/workspaces/bob/git/branch', JSON.stringify({
    name: 'topic',
    create: true,
  }));
  const empty = json(service, 'POST', '/api/workspaces/bob/git/branch', JSON.stringify({ name: ' ' }));
  const remote = json(service, 'POST', '/api/workspaces/bob/git/checkout', JSON.stringify({
    name: 'origin/release',
  }));
  assert.equal(discarded.succeeded, true);
  assert.equal(created.head.branch, 'topic');
  assert.equal(empty.succeeded, false);
  assert.equal(remote.head.branch, 'release');
});

test('a derived clone is labelled as a review workspace and can be refreshed in place', () => {
  const service = backend();
  const cloned = json(service, 'POST', '/api/source-clones', JSON.stringify({
    repository: 'https://git.example/widgets.git',
    branch: 'topic',
    revision: 'topic',
    derived: true,
  }));
  assert.equal(cloned.displayName, 'Review · topic');
  assert.equal(cloned.derived, true);
  assert.equal(cloned.sourceRevision, 'topic');
  const refreshed = json(service, 'POST', `/api/source-clones/${cloned.id}/refresh`);
  assert.equal(refreshed.commit, 'refreshed');
  const refused = service.handle({
    method: 'POST',
    path: '/api/source-clones/bob/refresh',
    query: '',
    body: null,
  });
  assert.equal(refused.status, 400);
});

test('refreshing a review workspace can move it onto another revision', () => {
  const service = backend();
  const cloned = json(service, 'POST', '/api/source-clones', JSON.stringify({
    repository: 'https://git.example/widgets.git',
    branch: 'topic',
    revision: 'topic',
    derived: true,
  }));
  const refreshed = json(service, 'POST', `/api/source-clones/${cloned.id}/refresh`, JSON.stringify({ revision: 'release' }));
  assert.equal(refreshed.id, cloned.id);
  assert.equal(refreshed.displayName, 'Review · release');
  assert.equal(refreshed.sourceRevision, 'release');
});

test('git and agent routes on cloned workspaces return not found', () => {
  const service = backend();
  const cloned = json(service, 'POST', '/api/source-clones', '{}');
  const id = cloned.id;
  assert.equal(service.handle({ method: 'GET', path: `/api/workspaces/${id}/git/head`, query: '', body: null }).status, 404);
  assert.equal(service.handle({ method: 'POST', path: `/api/workspaces/${id}/git/fetch`, query: '', body: '{}' }).status, 404);
  assert.equal(json(service, 'GET', `/api/workspaces/${id}/overview`).applicationCount, 0);
  assert.equal(service.handle({
    method: 'POST',
    path: `/api/workspaces/${id}/agent/messages`,
    query: '',
    body: JSON.stringify({ message: 'hi' }),
  }).status, 404);
});

test('missing workspace and capability ids return not found', () => {
  const service = backend();
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/missing/start', query: '', body: null }).status, 404);
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/missing/stop', query: '', body: null }).status, 404);
  assert.equal(service.handle({ method: 'GET', path: '/api/workspaces/missing/agent', query: '', body: null }).status, 404);
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/missing/git/push', query: '', body: '{}' }).status, 404);
  assert.equal(service.handle({ method: 'POST', path: '/api/capabilities/enable', query: '', body: '{}' }).status, 404);
  assert.equal(service.handle({ method: 'POST', path: '/api/capabilities/disable/missing', query: '', body: null }).status, 404);
});

test('start then stop cancels the checking phase', () => {
  const { service, step } = queuedBackend();
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/bob/stop', query: '', body: null }).status, 204);
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/bob/start', query: '', body: null }).status, 204);
  assert.equal(service.handle({ method: 'POST', path: '/api/workspaces/bob/stop', query: '', body: null }).status, 204);
  step();
  assert.equal(json(service, 'GET', '/api/workspaces/bob').state, 'Stopped');
});

test('lists Storefront validation flows and loads one by id', () => {
  const service = backend();
  const listed = JSON.parse(service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/validation-flows',
    query: 'application=Storefront',
    body: null,
  }).body!);
  const orders = JSON.parse(service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/validation-flows',
    query: 'application=Orders%20API',
    body: null,
  }).body!);
  const flow = json(service, 'GET', '/api/workspaces/bob/validation-flows/checkout-featured-goods');
  const missing = service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/validation-flows/missing',
    query: '',
    body: null,
  });
  assert.equal(listed.length, 3);
  assert.equal(listed[0].name, 'Checkout featured goods');
  assert.equal(listed[1].name, 'Checkout tote and lamp');
  assert.equal(orders.length, 3);
  assert.equal(orders[0].name, 'Pack the open ticket');
  assert.equal(flow.id, 'checkout-featured-goods');
  assert.equal(missing.status, 404);
});

test('bundled flows act then assert on Storefront and Orders API', () => {
  const service = backend();
  const all = json(service, 'GET', '/api/workspaces/bob/validation-flows') as Array<{
    application: string;
    steps: Array<{ action?: string; expectations?: unknown[] }>;
  }>;
  assert.equal(all.length, 6);
  assert.equal(all.filter(flow => flow.application === 'Storefront').length, 3);
  assert.equal(all.filter(flow => flow.application === 'Orders API').length, 3);
  assert.equal(all.every(flow =>
    flow.steps.length > 0
    && flow.steps.every(step => !!step.action && (step.expectations?.length ?? 0) > 0)
  ), true);
  assert.match(service.applicationHtml(9100) ?? '', /Reset catalog/);
  assert.match(service.applicationHtml(9101) ?? '', /Pack order/);
});

test('serves Inventory database catalog and default table query', () => {
  const service = backend();
  const names = json(service, 'GET', '/api/workspaces/bob/applications/Inventory/database/databases');
  const tables = JSON.parse(service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/applications/Inventory/database/tables',
    query: 'database=harbor',
    body: null,
  }).body!);
  const query = json(service, 'POST', '/api/workspaces/bob/applications/Inventory/database/query', JSON.stringify({
    database: 'harbor',
    sql: 'SELECT * FROM "products" LIMIT 50',
  }));
  const storefront = service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/applications/Storefront/database/databases',
    query: '',
    body: null,
  });
  assert.deepEqual(names.databases, ['harbor']);
  assert.deepEqual(tables.tables, ['products', 'orders']);
  assert.deepEqual(query.columns, ['id', 'name', 'price']);
  assert.equal(query.rows.length, 3);
  assert.equal(storefront.status, 404);
});

test('lists nested Storefront validation flows and quoted Inventory queries', () => {
  const service = backend();
  const nested = json(service, 'GET', '/api/workspaces/bob/applications/Storefront/validation-flows');
  const quoted = json(service, 'POST', '/api/workspaces/bob/applications/Inventory/database/query', JSON.stringify({
    database: 'harbor',
    sql: 'SELECT * FROM "orders" LIMIT 50',
  }));
  const missing = json(service, 'POST', '/api/workspaces/bob/applications/Inventory/database/query', JSON.stringify({
    database: 'harbor',
    sql: 'SELECT 1',
  }));
  const getQuery = service.handle({
    method: 'GET',
    path: '/api/workspaces/bob/applications/Inventory/database/query',
    query: '',
    body: null,
  });
  assert.equal(nested.length, 3);
  assert.deepEqual(quoted.columns, ['id', 'status', 'total']);
  assert.equal(quoted.rows.length, 2);
  assert.deepEqual(missing.columns, []);
  assert.equal(getQuery.status, 404);
});

test('unknown git action and empty commit bodies stay safe', () => {
  const service = backend();
  const other = json(service, 'POST', '/api/workspaces/bob/git/status', '{}');
  const emptyCommit = json(service, 'POST', '/api/workspaces/bob/git/commit', null);
  const invalid = json(service, 'POST', '/api/workspaces/bob/git/commit', '{"files":"nope"}');
  assert.equal(other.succeeded, true);
  assert.equal(emptyCommit.succeeded, false);
  assert.equal(invalid.succeeded, false);
});

test('forge answers what the definition says the host reports', () => {
  const service = backend();
  const shop = json(service, 'GET', '/api/workspaces/bob/forge');
  const checkout = json(service, 'GET', '/api/workspaces/lucy/forge');
  const docs = json(service, 'GET', '/api/workspaces/hector/forge');
  assert.equal(shop.availability, 'ready');
  assert.equal(shop.proposal.number, '44');
  assert.equal(shop.mergeability.state, 'unstable');
  assert.equal(shop.checks.length, 4, 'one passing, one failing, one running, one skipped');
  assert.equal(shop.checks.filter((check: { conclusion: string }) => check.conclusion === 'skipped').length, 1);
  assert.equal(checkout.proposal.number, '44', 'the reviewer reads the author\'s proposal');
  assert.deepEqual(shop.reviews.map((review: { state: string }) => review.state), ['CHANGES_REQUESTED']);
  assert.equal(docs.availability, 'unreachable');
  assert.ok(docs.detail.includes('502'));
});

test('forge reads as not installed when the definition says nothing', () => {
  const definition = loadFakeServerDefinition();
  delete definition.forge;
  const hosting = json(new FakeBackendService(definition), 'GET', '/api/workspaces/bob/forge');
  assert.equal(hosting.availability, 'notInstalled');
  assert.equal(hosting.proposal, null);
  assert.match(hosting.remedy, /capabilities bootstrap/);
});

test('the agent loop reports the task and what blocks it', () => {
  const service = backend();
  const shop = json(service, 'GET', '/api/workspaces/bob/agent').loop;
  const checkout = json(service, 'GET', '/api/workspaces/lucy/agent').loop;
  const docs = json(service, 'GET', '/api/workspaces/hector/agent').loop;
  assert.equal(shop.taskNumber, 44);
  assert.equal(shop.active, true);
  assert.ok(checkout.blockReason.includes('approve the review'));
  assert.equal(checkout.permissionRuleIds[0], 'forge.submit_review');
  assert.equal(docs.stopReason, 'forge.unreachable');
  assert.equal(docs.active, false);
});

test('messaging a reviewer leaves the author\'s branch alone', () => {
  const service = backend();
  const before = json(service, 'GET', '/api/workspaces/lucy/git/changes').fileCount;
  const texts: string[] = [];
  const unsubscribe = service.subscribeAgent('lucy', event => {
    if (event.type === 'session_update') texts.push(JSON.stringify(event.payload));
  });
  const result = service.handle({
    method: 'POST',
    path: '/api/workspaces/lucy/agent/messages',
    query: '',
    body: JSON.stringify({ message: 'how did it go?' }),
  });
  unsubscribe();
  const after = json(service, 'GET', '/api/workspaces/lucy/git/changes').fileCount;

  // Lucy reviews what Bob built: her tree is his branch checked out to read, so writing a file
  // into it would put her name on his work.
  assert.equal(result.status, 204);
  assert.equal(after, before);
  assert.match(texts.join('\n'), /review/);
  assert.doesNotMatch(texts.join('\n'), /PromoBanner/);
});

test('the demo serves the picked queue in the order it will be worked', () => {
  const service = backend();
  const queue = json(service, 'GET', '/api/tasks');
  assert.deepEqual(queue.map((task: { number: number }) => task.number), [44, 51, 48, 39, 36]);
  assert.equal(queue[0].heldByWorkspaceId, 'bob');
  assert.equal(queue[1].targetWorkspaceId, 'hector');
});

test('the demo offers only the open issues that are not queued yet', () => {
  const service = backend();
  const offered = json(service, 'GET', '/api/workspaces/bob/forge/issues');
  assert.deepEqual(offered.map((issue: { number: number }) => issue.number), [57, 58, 61]);
});

test('picking an issue puts it at the back of the queue and stops offering it', () => {
  const service = backend();
  json(service, 'POST', '/api/tasks', JSON.stringify({ workspaceId: 'bob', issueId: 'I-57' }));
  const queue = json(service, 'GET', '/api/tasks');
  const offered = json(service, 'GET', '/api/workspaces/bob/forge/issues');
  assert.equal(queue[queue.length - 1].number, 57);
  assert.deepEqual(offered.map((issue: { number: number }) => issue.number), [58, 61]);
});

test('the demo starts with Bob connected to GitHub and refuses a token without a host URL', () => {
  const service = backend();
  const source = json(service, 'GET', '/api/task-source');
  const bob = source.identities.find((identity: { workspaceId: string }) => identity.workspaceId === 'bob');
  assert.equal(bob.connected, true);
  assert.equal(bob.moduleId, 'github');
  assert.equal(bob.initials, 'B');
  assert.equal(bob.endpointUrl, 'https://github.com');

  const refused = service.handle({
    method: 'PUT',
    path: '/api/task-source',
    query: '',
    body: JSON.stringify({ workspaceId: 'frank', moduleId: 'forgejo', token: 'forgejo-token' }),
  });
  assert.equal(refused.status, 409);

  const saved = json(service, 'PUT', '/api/task-source', JSON.stringify({
    workspaceId: 'frank',
    moduleId: 'forgejo',
    endpointUrl: 'https://git.example.test',
    token: 'forgejo-token',
  }));
  const frank = saved.identities.find((identity: { workspaceId: string }) => identity.workspaceId === 'frank');
  assert.equal(frank.connected, true);
  assert.equal(frank.endpointUrl, 'https://git.example.test');
  const repositories = json(service, 'GET', '/api/task-source/repositories');
  const forgejo = repositories.find((row: { moduleId: string }) => row.moduleId === 'forgejo');
  assert.equal(forgejo.members[0].displayName, 'Frank');
});

test('picking with no workspace takes the issue from the task source', () => {
  const service = backend();
  json(service, 'POST', '/api/tasks', JSON.stringify({ issueId: 'I-57' }));
  const queue = json(service, 'GET', '/api/tasks');
  const offered = json(service, 'GET', '/api/task-source/issues');
  assert.equal(queue[queue.length - 1].number, 57);
  assert.deepEqual(offered.map((issue: { number: number }) => issue.number), [58, 61]);
});

test('a task a workspace is carrying is not removed, but can be released first', () => {
  const service = backend();
  const refused = service.handle({ method: 'DELETE', path: '/api/tasks/example/repository/I-44', query: '', body: null });
  assert.equal(refused.status, 409);

  service.handle({ method: 'POST', path: '/api/tasks/example/repository/I-44/release', query: '', body: null });
  const removed = service.handle({ method: 'DELETE', path: '/api/tasks/example/repository/I-44', query: '', body: null });
  assert.equal(removed.status, 204);
  assert.equal(json(service, 'GET', '/api/tasks').length, 4);
});

test('dragging a task to a position rewrites the order the demo serves', () => {
  const service = backend();
  const moved = service.handle({
    method: 'PUT', path: '/api/tasks/example/repository/I-44/position', query: '',
    body: JSON.stringify({ index: 2 }),
  });

  assert.equal(moved.status, 204);
  assert.deepEqual(
    json(service, 'GET', '/api/tasks').map((task: { number: number }) => task.number),
    [51, 48, 44, 39, 36],
  );
});

test('a position past the end of the queue parks the task at the end', () => {
  const service = backend();
  service.handle({
    method: 'PUT', path: '/api/tasks/example/repository/I-51/position', query: '',
    body: JSON.stringify({ index: 99 }),
  });

  assert.deepEqual(
    json(service, 'GET', '/api/tasks').map((task: { number: number }) => task.number),
    [44, 48, 39, 36, 51],
  );
});

test('a move with no position is refused rather than silently doing nothing', () => {
  // The demo answered 204 to every unknown verb once, so a reorder it never applied still read as
  // a success and the queue simply did not move.
  const service = backend();
  const refused = service.handle({
    method: 'PUT', path: '/api/tasks/example/repository/I-44/position', query: '', body: null,
  });

  assert.equal(refused.status, 404);
});

test('pointing a task at a workspace is served back on the queue', () => {
  const service = backend();
  service.handle({
    method: 'PUT', path: '/api/tasks/example/repository/I-48/target', query: '',
    body: JSON.stringify({ workspaceId: 'lucy' }),
  });

  const task = json(service, 'GET', '/api/tasks').find((item: { number: number }) => item.number === 48);
  assert.equal(task.targetWorkspaceId, 'lucy');
});

test('a dequeued task goes back to the open issues it came from', () => {
  // The demo once listed the queued issues nowhere else, so taking one out of the queue put it
  // nowhere at all: it vanished from the screen and could never be picked again.
  const service = backend();
  const before = json(service, 'GET', '/api/workspaces/bob/forge/issues') as Array<{ number: number }>;
  assert.ok(!before.some(issue => issue.number === 51));

  service.handle({ method: 'DELETE', path: '/api/tasks/example/repository/I-51', query: '', body: null });

  const after = json(service, 'GET', '/api/workspaces/bob/forge/issues') as Array<{ number: number }>;
  assert.ok(after.some(issue => issue.number === 51));
});

test('a dequeued task can be picked into the queue again', () => {
  const service = backend();
  service.handle({ method: 'DELETE', path: '/api/tasks/example/repository/I-51', query: '', body: null });

  const picked = service.handle({
    method: 'POST', path: '/api/tasks', query: '',
    body: JSON.stringify({ workspaceId: 'bob', issueId: 'I-51' }),
  });

  assert.equal(picked.status, 200);
  assert.deepEqual(
    json(service, 'GET', '/api/tasks').map((task: { number: number }) => task.number),
    [44, 48, 39, 36, 51],
  );
});

test('the Demo serves the workspace files a folder at a time and saves an edit into Git', () => {
  const service = backend();

  const top = json(service, 'GET', '/api/workspaces/bob/files/directory');
  const opened = JSON.parse(service.handle({ method: 'GET', path: '/api/workspaces/bob/files/file', query: '?path=README.md', body: null }).body!);
  const saved = service.handle({
    method: 'PUT',
    path: '/api/workspaces/bob/files/file',
    query: '',
    body: JSON.stringify({ path: 'README.md', content: `${opened.content}Edited in the Demo.\n`, version: opened.version }),
  });
  const changes = json(service, 'GET', '/api/workspaces/bob/git/changes');

  assert.ok(top.entries.some((entry: { name: string; changedFiles: number }) => entry.name === 'apps' && entry.changedFiles === 2));
  assert.equal(saved.status, 200);
  assert.ok(changes.root.files.some((file: { path: string }) => file.path === 'README.md'));
});

test('member prompts default per kind and keep customization when the kind changes', () => {
  const service = backend();
  const before = json(service, 'GET', '/api/workspaces/bob/agent/member');
  json(service, 'PUT', '/api/workspaces/bob/agent/member', JSON.stringify({
    kind: 'Author',
    systemPrompt: 'Ship the cards.',
    customizationPrompt: 'Keep the comma.',
  }));
  const changed = json(service, 'PUT', '/api/workspaces/bob/agent/member', JSON.stringify({ kind: 'DevReviewer' }));

  assert.equal(before.kind, 'Author');
  assert.match(before.systemPrompt, /^Edit the files/);
  assert.equal(changed.kind, 'DevReviewer');
  assert.match(changed.systemPrompt, /^Check that the change/);
  assert.equal(changed.customizationPrompt, 'Keep the comma.');
  assert.equal(changed.defaultSystemPrompt, changed.systemPrompt);
});

test('a Demo member is the kind its role reviews as until a kind is chosen', () => {
  const service = backend();

  assert.equal(json(service, 'GET', '/api/workspaces/hector/agent/member').kind, 'DevReviewer');
  assert.equal(json(service, 'GET', '/api/workspaces/lucy/agent/member').kind, 'PmReviewer');
  assert.equal(json(service, 'GET', '/api/workspaces/mia/agent/member').kind, 'EpicManager');
  assert.equal(json(service, 'GET', '/api/workspaces/frank/agent/member').kind, 'Author');
});

test('the Demo refuses a stale save with a conflict', () => {
  const service = backend();

  const saved = service.handle({
    method: 'PUT',
    path: '/api/workspaces/bob/files/file',
    query: '',
    body: JSON.stringify({ path: 'README.md', content: 'mine', version: 'demo-stale' }),
  });

  assert.equal(saved.status, 409);
  assert.equal(JSON.parse(saved.body!).title, 'File changed on the Server');
});

test('a member with a past conversation replays it when the transcript opens, and again after a reset', () => {
  const service = backend();
  const replayed = service.agentEventsAfter('frank', 0);
  const asked = replayed.filter(event => event.type === 'user_message');
  assert.ok(asked.length >= 25, 'Frank has a long conversation to scroll');
  assert.equal(service.agentEventsAfter('mia', 0).length, 0);
  service.reset();
  assert.equal(service.agentEventsAfter('frank', 0).length, replayed.length);
});

test('a reset reseeds history quietly, and a cursor from before it still sees the new history', () => {
  const service = backend();
  const cursor = service.agentEventsAfter('frank', 0).at(-1)!.sequence;
  const heard: unknown[] = [];
  service.subscribeAgent('frank', event => heard.push(event));
  service.reset();
  assert.equal(heard.length, 0, 'saved history is not a live event');
  assert.ok(service.agentEventsAfter('frank', cursor).length > 0);
});

test('Frank carries enough of everything to scroll', () => {
  const service = backend();
  const frank = json(service, 'GET', '/api/workspaces').find((workspace: { id: string }) => workspace.id === 'frank');
  const changes = json(service, 'GET', '/api/workspaces/frank/git/changes');
  const log = json(service, 'GET', '/api/workspaces/frank/git/log');
  assert.ok(frank.applications.length >= 50);
  assert.ok(changes.fileCount >= 50);
  assert.ok(log.commits.length >= 50);
});

test('the Demo task source carries issue and pull request descriptions for the task sheet', () => {
  const service = backend();
  const issues = json(service, 'GET', '/api/task-source/issues');
  const pulls = json(service, 'GET', '/api/task-source/pulls');
  assert.ok(issues.length > 0);
  assert.ok(issues.every((issue: { body?: string }) => (issue.body ?? '').length > 0));
  assert.match(pulls[0].body, /^Long product names/);
});

test('the Demo task source lists the example epic', () => {
  const service = backend();
  const epics = json(service, 'GET', '/api/task-source/epics');
  assert.equal(epics[0].number, 1);
  assert.equal(epics[0].title, 'Checkout that never forgets');
  assert.equal(epics[0].kind, 'milestone');
});

test('the Demo task source lists the tickets hanging off the example epic', () => {
  const service = backend();
  const tickets = json(service, 'GET', '/api/task-source/epics/1/tickets');
  assert.deepEqual(tickets.map((ticket: { number: number }) => ticket.number), [57, 61, 12]);
  assert.match(tickets[0].url, /\/issues\/57$/);
  assert.deepEqual(json(service, 'GET', '/api/task-source/epics/9/tickets'), []);
});

test('the Demo task source labels its issues and pulls and serves each conversation by number', () => {
  const service = backend();
  const read = (query: string) => JSON.parse(service.handle({ method: 'GET', path: '/api/task-source/comments', query, body: null }).body!);
  const issue = json(service, 'GET', '/api/task-source/issues').find((item: { number: number }) => item.number === 57);
  const pull = json(service, 'GET', '/api/task-source/pulls')[0];
  const thread = read('?moduleId=github&owner=example&repository=repository&number=57');
  assert.ok(issue.labels.some((label: { name: string }) => label.name === 'bug'));
  assert.equal(issue.comments, thread.length);
  assert.deepEqual(thread.map((comment: { author: string }) => comment.author), ['mia', 'bob', 'lucy']);
  assert.deepEqual([pull.author, pull.comments, pull.labels.length], ['bob', 2, 2]);
  assert.deepEqual(read('?moduleId=github&owner=example&repository=repository&number=999'), []);
  assert.deepEqual(read('?moduleId=github&owner=other&repository=other&number=57'), []);
  assert.deepEqual(read('?moduleId=forgejo&owner=example&repository=repository&number=57'), []);
  assert.deepEqual(read(''), []);
  json(service, 'DELETE', '/api/task-source');
  assert.deepEqual(read('?moduleId=github&owner=example&repository=repository&number=57'), []);
});
