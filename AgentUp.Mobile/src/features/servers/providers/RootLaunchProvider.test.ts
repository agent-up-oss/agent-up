import assert from 'node:assert/strict';
import test from 'node:test';
import { rootLaunchDestination } from './RootLaunchProvider';

test('waits for stored sign-in before choosing a route', () => {
  assert.equal(rootLaunchDestination(false, false), 'pending');
  assert.equal(rootLaunchDestination(false, true), 'pending');
});

test('renders connect in place when there is no saved sign-in', () => {
  assert.equal(rootLaunchDestination(true, false), 'connect');
});

test('redirects a saved sign-in to the workspace', () => {
  assert.equal(rootLaunchDestination(true, true), 'workspace');
});
