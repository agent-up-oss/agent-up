import assert from 'node:assert/strict';
import test from 'node:test';
import {
  isSheetPush,
  phoneSheetStack,
  sheetSlotAppear,
  type PhoneSheetStack,
} from './PhoneSheetStackProvider';

const empty: PhoneSheetStack = { base: null, cover: null };
const member: PhoneSheetStack = { base: { kind: 'member', workspaceId: 'bob' }, cover: null };
const memberFile: PhoneSheetStack = {
  base: { kind: 'member', workspaceId: 'bob' },
  cover: { kind: 'file', path: 'README.md' },
};
const memberApp: PhoneSheetStack = {
  base: { kind: 'member', workspaceId: 'bob' },
  cover: { kind: 'application', name: 'Storefront' },
};
const repo: PhoneSheetStack = { base: { kind: 'repo', id: 'github/shop/store' }, cover: null };
const repoTask: PhoneSheetStack = {
  base: { kind: 'repo', id: 'github/shop/store' },
  cover: { kind: 'task', id: 'issue-45' },
};

test('a phone draws a member sheet, and a file or application over it', () => {
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 0, openWorkspaceId: 'bob', openRepoId: null, openTask: null, section: 'overview',
  }), member);
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 0, openWorkspaceId: 'bob', openRepoId: null, openTask: null, section: 'file',
    openFile: 'README.md',
  }), memberFile);
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 0, openWorkspaceId: 'bob', openRepoId: null, openTask: null, section: 'application',
    applicationName: 'Storefront',
  }), memberApp);
});

test('a phone draws a repository sheet, and a task over it, only on Tasks', () => {
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 1, openWorkspaceId: null, openRepoId: 'github/shop/store', openTask: 'issue-45',
    section: 'overview',
  }), repoTask);
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 0, openWorkspaceId: null, openRepoId: 'github/shop/store', openTask: 'issue-45',
    section: 'overview',
  }), empty);
  assert.deepEqual(phoneSheetStack({
    phone: false, nav: 1, openWorkspaceId: 'bob', openRepoId: 'github/shop/store', openTask: 'issue-45',
    section: 'file', openFile: 'README.md',
  }), empty);
});

test('a member on screen wins over a lingering repository', () => {
  assert.deepEqual(phoneSheetStack({
    phone: true, nav: 1, openWorkspaceId: 'bob', openRepoId: 'github/shop/store', openTask: 'issue-45',
    section: 'overview',
  }).base, { kind: 'member', workspaceId: 'bob' });
});

test('a file section with no path does not open an empty covering sheet', () => {
  assert.equal(phoneSheetStack({
    phone: true, nav: 0, openWorkspaceId: 'bob', openRepoId: null, openTask: null, section: 'file',
  }).cover, null);
});

test('opening a member or a repository from the tab page is a push', () => {
  assert.equal(isSheetPush(empty, member), true);
  assert.equal(isSheetPush(empty, repo), true);
  assert.equal(isSheetPush(empty, repoTask), true);
  assert.equal(sheetSlotAppear(empty, member, 'base'), 'animated');
  assert.equal(sheetSlotAppear(empty, repo, 'base'), 'animated');
});

test('a nested first open slides only the covering sheet; the stack under it is already open', () => {
  assert.equal(sheetSlotAppear(empty, repoTask, 'cover'), 'animated');
  assert.equal(sheetSlotAppear(empty, repoTask, 'base'), 'open');
  assert.equal(sheetSlotAppear(member, memberFile, 'cover'), 'animated');
  assert.equal(sheetSlotAppear(repo, repoTask, 'cover'), 'animated');
});

test('jumping from a member page to a task replaces the covering sheet and the stack under it', () => {
  assert.equal(isSheetPush(member, repoTask), false);
  assert.equal(isSheetPush(memberFile, repoTask), false);
  assert.equal(sheetSlotAppear(member, repoTask, 'base'), 'open');
  assert.equal(sheetSlotAppear(member, repoTask, 'cover'), 'open');
  assert.equal(sheetSlotAppear(memberFile, repoTask, 'cover'), 'open');
});

test('switching a covering sheet to another page at the same depth stays open', () => {
  assert.equal(sheetSlotAppear(memberFile, memberApp, 'cover'), 'open');
  assert.equal(sheetSlotAppear(memberFile, {
    base: { kind: 'member', workspaceId: 'bob' },
    cover: { kind: 'file', path: 'src/app.ts' },
  }, 'cover'), 'open');
  assert.equal(sheetSlotAppear(repoTask, {
    base: { kind: 'repo', id: 'github/shop/store' },
    cover: { kind: 'task', id: 'issue-51' },
  }, 'cover'), 'open');
  assert.equal(sheetSlotAppear(repo, { base: { kind: 'repo', id: 'forgejo/shop/store' }, cover: null }, 'base'), 'open');
});
