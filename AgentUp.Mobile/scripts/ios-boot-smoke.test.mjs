import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import test from 'node:test';

const require = createRequire(import.meta.url);
const { VOID_PATCHED_MARKER } = require('../plugins/withIosLaunchAbortGuards.js');
const {
  evaluateLaunchObservation,
  findBuiltApp,
  inspectIosApp,
  parseSimctlLaunchPid,
  pidIsAlive,
  pickIos27Runtime,
  pickIphoneDeviceType,
  resolveIosXcode,
  waitFor,
  NeverGoingToHappen,
} = await import('./ios-boot-smoke.mjs');

const here = path.dirname(fileURLToPath(import.meta.url));

test('refuses a binary that still has the prebuilt React core without the abort guard', () => {
  const app = fs.mkdtempSync(path.join(os.tmpdir(), 'ios-boot-app-'));
  const framework = path.join(app, 'Frameworks', 'React.framework');
  fs.mkdirSync(framework, { recursive: true });
  fs.writeFileSync(path.join(framework, 'React'), 'ObjCTurboModule::performVoidMethodInvocation @throw');
  assert.throws(() => inspectIosApp(app), /prebuilt React\.xcframework/);
});

test('accepts a binary that compiled the abort-guard log path into React', () => {
  const app = fs.mkdtempSync(path.join(os.tmpdir(), 'ios-boot-app-'));
  const framework = path.join(app, 'Frameworks', 'React.framework');
  fs.mkdirSync(framework, { recursive: true });
  fs.writeFileSync(path.join(framework, 'React'), `padding ${VOID_PATCHED_MARKER} padding`);
  const result = inspectIosApp(app);
  assert.equal(result.found, true);
  assert.equal(path.basename(result.path), 'React');
});

test('requires an iOS 27 simulator runtime instead of silently using iOS 26', () => {
  assert.throws(
    () => pickIos27Runtime([{ name: 'iOS 26.1', version: '26.1', isAvailable: true }]),
    /iOS 27 simulator runtime/,
  );
  const runtime = pickIos27Runtime([
    { name: 'iOS 27.2', version: '27.2', isAvailable: true, identifier: 'new' },
    { name: 'iOS 27.1', version: '27.1', isAvailable: true, identifier: 'old' },
  ]);
  assert.equal(runtime.identifier, 'new');
});

test('picks the newest iPhone device type the image ships', () => {
  const device = pickIphoneDeviceType([
    { name: 'iPhone 16', identifier: '16' },
    { name: 'iPhone 17 Pro', identifier: '17' },
    { name: 'iPad Pro 13-inch', identifier: 'pad' },
  ]);
  assert.equal(device.identifier, '17');
});

test('parses the pid simctl launch prints', () => {
  assert.equal(parseSimctlLaunchPid('net.themassiveone.agent-up.ios: 61234\n'), 61234);
  assert.equal(parseSimctlLaunchPid('nothing'), null);
});

test('treats a TurboModule SIGABRT as a fatal launch failure', () => {
  const verdict = evaluateLaunchObservation({
    logs: '',
    pidAlive: false,
    crashes: [{
      fileName: 'AgentUp-2026-11-30-1909.crash',
      body: 'Exception Type: EXC_CRASH (SIGABRT)\nfacebook::react::ObjCTurboModule::performVoidMethodInvocation',
    }],
  });
  assert.equal(verdict.ok, false);
  assert.equal(verdict.fatal, true);
  assert.match(verdict.reason, /aborted/);
});

test('passes on a pending first-paint line from simctl stderr and fails a dead pid', () => {
  const ready = evaluateLaunchObservation({
    logs: 'Agent-Up[61234] agent-up.ios.boot-ready view=pending',
    pidAlive: true,
    crashes: [],
  });
  const died = evaluateLaunchObservation({ logs: '', pidAlive: false, crashes: [] });
  assert.deepEqual(ready, { ok: true, view: 'pending' });
  assert.equal(died.ok, false);
  assert.equal(died.fatal, true);
});

test('probes the host pid simctl launch printed rather than /bin/kill in the guest', () => {
  assert.equal(pidIsAlive(0), false);
  assert.equal(pidIsAlive(7, { probe: () => true }), true);
  assert.equal(pidIsAlive(7, { probe: () => { throw Object.assign(new Error('ESRCH'), { code: 'ESRCH' }); } }), false);
});

test('fails a wait as soon as the process is never going to appear', async () => {
  await assert.rejects(
    () => waitFor('boot', async () => {
      throw new NeverGoingToHappen('The shipping iOS client died before first paint.');
    }, { timeoutMs: 1_000, pause: async () => {} }),
    /died before first paint/,
  );
});

test('resolves the Expo-generated workspace and the one .app product', () => {
  const ios = fs.mkdtempSync(path.join(os.tmpdir(), 'ios-boot-xcode-'));
  fs.mkdirSync(path.join(ios, 'AgentUp.xcworkspace'));
  fs.mkdirSync(path.join(ios, 'AgentUp.xcodeproj'));
  fs.mkdirSync(path.join(ios, 'Pods.xcworkspace'));
  const { workspace, scheme } = resolveIosXcode(ios);
  assert.equal(scheme, 'AgentUp');
  assert.equal(path.basename(workspace), 'AgentUp.xcworkspace');

  const products = fs.mkdtempSync(path.join(os.tmpdir(), 'ios-boot-products-'));
  fs.mkdirSync(path.join(products, 'AgentUp.app'));
  assert.equal(path.basename(findBuiltApp(products)), 'AgentUp.app');
});

test('keeps the boot-ready token identical in the client and the launch waiter', () => {
  const client = fs.readFileSync(path.join(here, '../src/features/servers/providers/IosBootProbeProvider.ts'), 'utf8');
  const waiter = fs.readFileSync(path.join(here, 'ios-boot-smoke.mjs'), 'utf8');
  const fromClient = client.match(/IOS_BOOT_READY_TOKEN = '([^']+)'/)?.[1];
  const fromWaiter = waiter.match(/const BOOT_READY = '([^']+)'/)?.[1];
  assert.equal(fromClient, fromWaiter);
  assert.equal(fromClient, 'agent-up.ios.boot-ready');
});
