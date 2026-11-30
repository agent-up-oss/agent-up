import assert from 'node:assert/strict';
import test from 'node:test';
import { rootIndexView, rootLaunchDestination } from './RootLaunchProvider';

test('waits for stored sign-in before choosing a route', () => {
  assert.equal(rootLaunchDestination(false, false), 'pending');
  assert.equal(rootLaunchDestination(false, true), 'pending');
  assert.equal(rootIndexView(false, false), 'pending');
});

test('renders connect in place when there is no saved sign-in', () => {
  assert.equal(rootLaunchDestination(true, false), 'connect');
  assert.equal(rootIndexView(true, false), 'connect');
});

test('hands a saved sign-in to the workspace after the first screen has layout', () => {
  assert.equal(rootLaunchDestination(true, true), 'workspace');
  assert.equal(rootIndexView(true, true), 'workspace-handoff');
});
