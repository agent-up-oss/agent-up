import assert from 'node:assert/strict';
import { test } from 'node:test';
import { coordination } from './CoordinationProvider';

test('coordination uses the connected server and cancels only the named run', async () => {
  const calls: string[] = [];
  const request: typeof fetch = async (input, init) => {
    calls.push([init?.method ?? 'GET', String(input), init?.body ?? ''].join(' '));
    assert.equal(new Headers(init?.headers).get('authorization'), 'Bearer test');
    return Response.json({ run: null });
  };
  const server = { url: 'http://localhost:5000', accessToken: 'test' };
  await coordination(server, undefined, request);
  await coordination(server, { goal: 'Verify' }, request);
  await coordination(server, { cancel: 'one/two' }, request);
  assert.deepEqual(calls, [
    'GET http://localhost:5000/api/coordination ',
    'POST http://localhost:5000/api/coordination {"goal":"Verify"}',
    'DELETE http://localhost:5000/api/coordination/one%2Ftwo ',
  ]);
});
