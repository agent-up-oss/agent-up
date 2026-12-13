import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const require = createRequire(import.meta.url);
const {
  TURBO_MODULE_RELATIVE,
  SCREEN_RELATIVE,
  LOG_RELATIVE,
  patchBootConsoleLog,
  PREBUILT_RNCORE_OFF,
  RN_DEP_OFF,
  patchVoidTurboModule,
  patchScreenSnapshot,
  patchPodfileCompileFromSource,
  applyIosLaunchAbortGuards,
} = require('../plugins/withIosLaunchAbortGuards');

const VOID_SOURCE = `} @catch (NSException *exception) {
    @throw addModuleIdentityToException(exception, std::string{moduleName}, methodNameStr);
  }

void ObjCTurboModule::performVoidMethodInvocation()
{
  @try {
    [inv invokeWithTarget:strongModule];
  } @catch (NSException *exception) {
    // Void methods are always async, re-throw instead of converting to
    // JSError, same as the async branch in performMethodInvocation.
    @throw addModuleIdentityToException(exception, std::string{moduleName}, methodNameStr);
  } @finally {
    [retainedObjectsForInvocation removeAllObjects];
  }
}
`;

const LOG_SOURCE = 'os_log_with_type(RCTLogForLogSource(source), RCTLogTypeForLogLevel(level), "%{public}s", message.UTF8String);';

const SCREEN_SOURCE = `- (void)addSnapshotToView
{
  // if we dismissed the view natively, it will already be detached from view hierarchy
  if (self.view.window == nil) {
    return;
  }

  // The snapshot is added inside the screen view instead of replacing it, so \`self.view\` remains
  // the view UIKit captured for the ongoing transition and is torn down (with the snapshot)
  // consistently. Replacing the view mid-transition made iOS 26 teardown re-insert the original
  // view into the hierarchy and remove only the snapshot, leaving a view that blocked all touches.
  UIView *snapshot = [self.view snapshotViewAfterScreenUpdates:self.screenView.snapshotAfterUpdates];
  snapshot.frame = self.view.bounds;
  // fill the whole screen view with the snapshot
  snapshot.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
  [self.view addSubview:snapshot];
}
`;

test('logs async void TurboModule NSExceptions instead of rethrowing them', () => {
  const { contents, changed } = patchVoidTurboModule(VOID_SOURCE);
  assert.equal(changed, true);
  assert.match(contents, /RCTLogError/);
  assert.equal([...contents.matchAll(/@throw addModuleIdentityToException/g)].length, 1);
  assert.equal(patchVoidTurboModule(contents).changed, false);
});

test('refuses a TurboModule source that no longer has the void-method throw', () => {
  assert.throws(
    () => patchVoidTurboModule('void ObjCTurboModule::performVoidMethodInvocation() {}'),
    /performVoidMethodInvocation @throw marker is missing/,
  );
});

test('skips empty RNSScreen snapshots and swallows snapshot NSExceptions', () => {
  const { contents, changed } = patchScreenSnapshot(SCREEN_SOURCE);
  assert.equal(changed, true);
  assert.match(contents, /CGRectIsEmpty\(self\.view\.bounds\)/);
  assert.match(contents, /addSnapshotToView skipped/);
  assert.match(contents, /@try/);
  assert.equal(patchScreenSnapshot(contents).changed, false);
});

test('refuses a screen source that no longer has the snapshot call', () => {
  assert.throws(
    () => patchScreenSnapshot('// if we dismissed the view natively, it will already be detached from view hierarchy\n  if (self.view.window == nil) {\n    return;\n  }\n'),
    /snapshotViewAfterScreenUpdates call is missing/,
  );
});

test('patches the lockfile-pinned React Native and screens sources', () => {
  const mobileRoot = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
  const turboSource = fs.readFileSync(path.join(mobileRoot, TURBO_MODULE_RELATIVE), 'utf8');
  const screenSource = fs.readFileSync(path.join(mobileRoot, SCREEN_RELATIVE), 'utf8');
  const turbo = patchVoidTurboModule(turboSource);
  const screen = patchScreenSnapshot(screenSource);
  assert.equal(turbo.changed, true);
  assert.match(turbo.contents, /RCTLogError/);
  assert.match(turbo.contents, /#import <React\/RCTLog.h>/);
  assert.equal(screen.changed, true);
  assert.match(screen.contents, /addSnapshotToView skipped/);
});

test('writes the abort guards and boot console mirror under the Mobile project root', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'agent-up-ios-guards-'));
  try {
    const turboPath = path.join(root, TURBO_MODULE_RELATIVE);
    const screenPath = path.join(root, SCREEN_RELATIVE);
    const logPath = path.join(root, LOG_RELATIVE);
    fs.mkdirSync(path.dirname(logPath), { recursive: true });
    fs.writeFileSync(logPath, LOG_SOURCE);
    fs.mkdirSync(path.dirname(turboPath), { recursive: true });
    fs.mkdirSync(path.dirname(screenPath), { recursive: true });
    fs.writeFileSync(turboPath, VOID_SOURCE);
    fs.writeFileSync(screenPath, SCREEN_SOURCE);

    const first = applyIosLaunchAbortGuards(root);
    assert.equal(first.turboModule.changed, true);
    assert.equal(first.screen.changed, true);
    assert.equal(first.bootConsole.changed, true);
    assert.match(fs.readFileSync(turboPath, 'utf8'), /RCTLogError/);
    assert.match(fs.readFileSync(screenPath, 'utf8'), /addSnapshotToView skipped/);

    const second = applyIosLaunchAbortGuards(root);
    assert.equal(second.turboModule.changed, false);
    assert.equal(second.screen.changed, false);
    assert.equal(second.bootConsole.changed, false);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('forces the iOS Podfile off the prebuilt React.xcframework', () => {
  const { contents, changed } = patchPodfileCompileFromSource("require 'json'\n");
  assert.equal(changed, true);
  assert.equal(contents.startsWith(`${PREBUILT_RNCORE_OFF}\n${RN_DEP_OFF}\n`), true);
  assert.equal(patchPodfileCompileFromSource(contents).changed, false);
});

test('writes the Podfile compile-from-source switch next to the source patches', () => {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), 'agent-up-ios-podfile-'));
  try {
    const turboPath = path.join(root, TURBO_MODULE_RELATIVE);
    const screenPath = path.join(root, SCREEN_RELATIVE);
    const logPath = path.join(root, LOG_RELATIVE);
    fs.mkdirSync(path.dirname(logPath), { recursive: true });
    fs.writeFileSync(logPath, LOG_SOURCE);
    const iosRoot = path.join(root, 'ios');
    const podfilePath = path.join(iosRoot, 'Podfile');
    fs.mkdirSync(path.dirname(turboPath), { recursive: true });
    fs.mkdirSync(path.dirname(screenPath), { recursive: true });
    fs.mkdirSync(iosRoot, { recursive: true });
    fs.writeFileSync(turboPath, VOID_SOURCE);
    fs.writeFileSync(screenPath, SCREEN_SOURCE);
    fs.writeFileSync(podfilePath, "require 'json'\n");

    const first = applyIosLaunchAbortGuards(root, iosRoot);
    assert.equal(first.podfile.changed, true);
    assert.match(fs.readFileSync(podfilePath, 'utf8'), /RCT_USE_PREBUILT_RNCORE.*0/);
    assert.equal(applyIosLaunchAbortGuards(root, iosRoot).podfile.changed, false);
  } finally {
    fs.rmSync(root, { recursive: true, force: true });
  }
});

test('mirrors only the boot probe to stderr and keeps unified logging intact', () => {
  const { contents, changed } = patchBootConsoleLog(LOG_SOURCE);
  assert.equal(changed, true);
  assert.ok(contents.includes(LOG_SOURCE));
  assert.match(contents, /hasPrefix:@"agent-up\.ios\.boot-ready view="/);
  assert.match(contents, /fprintf\(stderr, "%s\\n", message\.UTF8String\)/);
  assert.match(contents, /fflush\(stderr\)/);
  assert.equal(patchBootConsoleLog(contents).changed, false);
  assert.throws(() => patchBootConsoleLog('upstream changed'), /default log function is missing/);
});

test('patches the pinned React Native default logger used in Release', () => {
  const mobileRoot = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');
  const source = fs.readFileSync(path.join(mobileRoot, LOG_RELATIVE), 'utf8');
  const patched = patchBootConsoleLog(source);
  assert.equal(patched.changed, true);
  assert.match(patched.contents, /fflush\(stderr\)/);
});
