import assert from 'node:assert/strict';
import { test } from 'node:test';
import {
  pageSheetDraggedOffset,
  pageSheetFocuses,
  pageSheetHandleFallback,
  pageSheetHandleReach,
  pageSheetRestOffset,
  pageSheetTakesDrag,
  settlePageSheet,
} from './PageSheetProvider';

test('a drag down on the head moves the sheet', () => {
  assert.equal(pageSheetTakesDrag({ fromTop: 40, handleHeight: 82, dx: 0, dy: 20 }), true);
});

test('a drag that starts just short of the head still moves the sheet', () => {
  assert.equal(pageSheetTakesDrag({ fromTop: 82 + pageSheetHandleReach, handleHeight: 82, dx: 0, dy: 20 }), true);
  assert.equal(pageSheetTakesDrag({ fromTop: -pageSheetHandleReach, handleHeight: 82, dx: 0, dy: 20 }), true);
});

test('a drag that starts well below the head stays with the page', () => {
  assert.equal(pageSheetTakesDrag({ fromTop: 83 + pageSheetHandleReach, handleHeight: 82, dx: 0, dy: 20 }), false);
});

test('an unmeasured head still has a handle', () => {
  assert.equal(pageSheetTakesDrag({ fromTop: pageSheetHandleFallback + pageSheetHandleReach, handleHeight: null, dx: 0, dy: 20 }), true);
  assert.equal(pageSheetTakesDrag({ fromTop: pageSheetHandleFallback + pageSheetHandleReach + 1, handleHeight: 0, dx: 0, dy: 20 }), false);
});

test('a slanted pull down still closes, but a tap, a sideways move or a drag up does not', () => {
  assert.equal(pageSheetTakesDrag({ fromTop: 40, handleHeight: 82, dx: 20, dy: 20 }), true);
  assert.equal(pageSheetTakesDrag({ fromTop: 40, handleHeight: 82, dx: 0, dy: 3 }), false);
  assert.equal(pageSheetTakesDrag({ fromTop: 40, handleHeight: 82, dx: 40, dy: 12 }), false);
  assert.equal(pageSheetTakesDrag({ fromTop: 40, handleHeight: 82, dx: 0, dy: -20 }), false);
});

test('the sheet follows a finger down and resists a pull up', () => {
  assert.equal(pageSheetDraggedOffset(120), 120);
  assert.equal(pageSheetDraggedOffset(-100), -20);
});

test('a light flick down closes the sheet whatever the distance', () => {
  assert.equal(settlePageSheet({ offset: 20, velocity: 0.5, height: 800 }), 'closed');
});

test('a slow release closes the sheet past a short pull, however tall the sheet', () => {
  assert.equal(settlePageSheet({ offset: 90, velocity: 0.1, height: 800 }), 'open');
  assert.equal(settlePageSheet({ offset: 100, velocity: 0.1, height: 800 }), 'closed');
  assert.equal(settlePageSheet({ offset: 70, velocity: 0.1, height: 400 }), 'open');
  assert.equal(settlePageSheet({ offset: 85, velocity: 0.1, height: 400 }), 'closed');
});

test('a flick back up reopens a sheet dragged far down', () => {
  assert.equal(settlePageSheet({ offset: 500, velocity: -1.2, height: 800 }), 'open');
});

test('a replace starts open; a first presentation starts off-screen', () => {
  assert.equal(pageSheetRestOffset('open', 800), 0);
  assert.equal(pageSheetRestOffset('animated', 800), 800);
});

test('a full-screen sheet does not steal focus on web', () => {
  assert.equal(pageSheetFocuses('web'), false);
  assert.equal(pageSheetFocuses('ios'), true);
  assert.equal(pageSheetFocuses('android'), true);
});
