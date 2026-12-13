import assert from 'node:assert/strict';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import { createRequire } from 'node:module';
import { fileURLToPath } from 'node:url';
import test from 'node:test';
import { EventEmitter } from 'node:events';
import { PassThrough } from 'node:stream';
import { spawn } from 'node:child_process';

const require = createRequire(import.meta.url);
const { VOID_PATCHED_MARKER } = require('../plugins/withIosLaunchAbortGuards.js');
const {
  bootLogShowCommand,
  bootLogStreamCommand,
  bootSimulatorLogShowCommand,
  createIos27Simulator,
  evaluateLaunchObservation,
  findBuiltApp,
  formatLaunchFailureLog,
  inspectIosApp,
  isNoSuchProcessLaunchError,
  launchIosAppProcess,
  launchIosAppConsole,
  logStreamDroppedEvents,
  mergeBootLogs,
  openSimulatorForDevice,
  parseBootReadyView,
  parseSimctlLaunchPid,
  pidIsAlive,
  pickIos27LaunchTarget,
  pickIos27Runtime,
  pickIphoneDeviceType,
  readBootShowLogs,
  resolveIosXcode,
  resolveSimulatorUiApp,
  shouldRefreshBootShowLogs,
  waitFor,
  NeverGoingToHappen,
} = await import('./ios-boot-smoke.mjs');

const here = path.dirname(fileURLToPath(import.meta.url));

function consoleChild() {
  return Object.assign(new EventEmitter(), {
    stdout: new PassThrough(), stderr: new PassThrough(),
    kill() { this.killed = true; },
  });
}

test('macOS terminal wrapper delivers a receipt before the attached command exits', {
  skip: process.platform !== 'darwin',
}, async () => {
  let child;
  try {
    const result = await launchIosAppConsole('UDID', 'net.agent-up', {
      timeoutMs: 2_000,
      spawnProcess: (command, args, options) => {
        // Stand in for simctl's stdio buffering: emit only when stdout is a tty.
        const fixture = 'if (process.stdout.isTTY) process.stdout.write("net.agent-up: 61234\\n"); setTimeout(() => {}, 3000);';
        child = spawn(command, [...args.slice(0, 2), process.execPath, '-e', fixture], options);
        return child;
      },
    });
    assert.equal(parseSimctlLaunchPid(result.stdout), 61234);
    assert.equal(child.exitCode, null);
  } finally {
    child?.kill('SIGTERM');
  }
});

test('console launch resolves on a split pid receipt and keeps capturing first paint', async () => {
  const child = consoleChild();
  let captured = '';
  const launched = launchIosAppConsole('UDID', 'net.agent-up', {
    spawnProcess: (command, args, options) => {
      assert.equal(command, 'script');
      assert.deepEqual(args, ['-q', '/dev/null', 'xcrun', 'simctl', 'launch', '--console-pty', 'UDID', 'net.agent-up']);
      assert.equal(options.stdio[0], 'ignore');
      return child;
    },
    onData: chunk => { captured += chunk; },
  });
  child.stdout.write('net.agent-up: ');
  child.stdout.write('61234\r\n');
  assert.equal(parseSimctlLaunchPid((await launched).stdout), 61234);
  assert.equal(child.killed, undefined);
  child.stderr.write('agent-up.ios.boot-ready view=connect\n');
  assert.equal(parseBootReadyView(captured), 'connect');
  child.emit('close', 0);
});

test('recognizes the PID after macOS terminal EOT echo from the failed CI run', async () => {
  const child = consoleChild();
  const launched = launchIosAppConsole('UDID', 'net.agent-up', { spawnProcess: () => child });
  child.stdout.write('^D\b\bnet.agent-up: 61234\r\n');
  assert.equal(parseSimctlLaunchPid((await launched).stdout), 61234);
  child.emit('close', 0);
});

test('console launch rejects early exit and spawn errors without waiting for timeout', async () => {
  for (const event of ['close', 'error']) {
    const child = consoleChild();
    const launched = launchIosAppConsole('UDID', 'net.agent-up', { spawnProcess: () => child });
    child.stderr.write('launch failed\n');
    child.emit(event, event === 'close' ? 1 : new Error('spawn failed'));
    await assert.rejects(launched, /failed/);
  }
});

test('console launch kills a hung attachment and reports a retryable timeout', async () => {
  const child = consoleChild();
  await assert.rejects(launchIosAppConsole('UDID', 'net.agent-up', {
    spawnProcess: () => child, timeoutMs: 5,
  }), { code: 'ETIMEDOUT' });
  assert.equal(child.killed, true);
});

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

test('does not pair iPhone 18 Pro with an iPhone 19-only iOS 27 runtime', () => {
  const target = pickIos27LaunchTarget(
    [{
      name: 'iOS 27.2',
      version: '27.2',
      isAvailable: true,
      identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4',
      supportedDeviceTypes: [
        { name: 'iPhone 19 Pro', identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-19-Pro' },
      ],
    }],
    [
      { name: 'iPhone 18 Pro', identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro' },
      { name: 'iPhone 19 Pro', identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-19-Pro' },
    ],
  );
  assert.equal(target.runtime.identifier, 'com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4');
  assert.equal(target.deviceTypes[0].identifier, 'com.apple.CoreSimulator.SimDeviceType.iPhone-19-Pro');
});

test('prefers a generic iOS 27 runtime over a device-locked one at the same version', () => {
  const target = pickIos27LaunchTarget(
    [
      {
        name: 'iOS 27.2',
        version: '27.2',
        isAvailable: true,
        identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-27-2-iPhone19-4',
        supportedDeviceTypes: [
          { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-19-Pro' },
        ],
      },
      {
        name: 'iOS 27.2',
        version: '27.2',
        isAvailable: true,
        identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-27-2',
        supportedDeviceTypes: [
          { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro' },
        ],
      },
    ],
    [
      { name: 'iPhone 18 Pro', identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro' },
      { name: 'iPhone 19 Pro', identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-19-Pro' },
    ],
  );
  assert.equal(target.runtime.identifier, 'com.apple.CoreSimulator.SimRuntime.iOS-27-2');
  assert.equal(target.deviceTypes[0].identifier, 'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro');
});

test('opens Device Hub on Xcode 27 instead of a Simulator.app path that does not exist', async () => {
  const opened = [];
  const developerDir = '/Applications/Xcode_27.1.app/Contents/Developer';
  const app = await openSimulatorForDevice('UDID-27', {
    developerDir,
    exists: candidate => candidate.endsWith('DeviceHub.app'),
    execOpen: async args => {
      opened.push(args);
    },
    isRunning: async () => true,
    wait: async (_description, condition) => condition(),
  });
  assert.equal(
    resolveSimulatorUiApp(developerDir, { exists: candidate => candidate.endsWith('DeviceHub.app') }).path,
    '/Applications/Xcode_27.1.app/Contents/Applications/DeviceHub.app',
  );
  assert.equal(app.processName, 'DeviceHub');
  assert.deepEqual(opened, [[
    '-a',
    '/Applications/Xcode_27.1.app/Contents/Applications/DeviceHub.app',
    '--args',
    '-CurrentDeviceUDID',
    'UDID-27',
  ]]);
});

test('still opens Simulator.app when Device Hub is absent', async () => {
  const opened = [];
  await openSimulatorForDevice('UDID-16', {
    developerDir: '/Applications/Xcode.app/Contents/Developer',
    exists: candidate => candidate.endsWith('Simulator.app') && candidate.includes('/Developer/'),
    execOpen: async args => {
      opened.push(args);
    },
    isRunning: async () => true,
    wait: async (_description, condition) => condition(),
  });
  assert.deepEqual(opened, [[
    '-a',
    '/Applications/Xcode.app/Contents/Developer/Applications/Simulator.app',
    '--args',
    '-CurrentDeviceUDID',
    'UDID-16',
  ]]);
});

test('refuses to guess when neither Device Hub nor Simulator.app is installed', () => {
  assert.throws(
    () => resolveSimulatorUiApp('/Applications/Xcode_27.1.app/Contents/Developer', { exists: () => false }),
    /DeviceHub.app/,
  );
});

test('streams unified logs through host log, not a simctl spawn that blocks launch', () => {
  const stream = bootLogStreamCommand();
  assert.equal(stream.command, 'log');
  assert.equal(stream.args.includes('simctl'), false);
  assert.equal(stream.args.includes('spawn'), false);
  assert.ok(stream.args.includes('agent-up.ios.boot-ready') || stream.args.some(arg => arg.includes('agent-up.ios.boot-ready')));
});

test('recovers first paint from log show when live streaming drops events', async () => {
  const show = bootLogShowCommand();
  assert.equal(show.command, 'log');
  assert.equal(show.args.includes('show'), true);
  assert.equal(show.args.includes('--info'), true);
  assert.equal(show.args.includes('--debug'), true);
  assert.equal(logStreamDroppedEvents('=== Messages dropped during live streaming (use `log show` to see what they were)'), true);
  assert.equal(shouldRefreshBootShowLogs(0, 1), true);
  assert.equal(shouldRefreshBootShowLogs(10, 100), false);
  const shown = await readBootShowLogs({
    exec: async () => ({ stdout: 'Agent-Up[1] agent-up.ios.boot-ready view=pending\n', stderr: '' }),
  });
  const logs = mergeBootLogs('=== Messages dropped during live streaming', shown);
  assert.deepEqual(evaluateLaunchObservation({ logs, pidAlive: true, crashes: [] }), { ok: true, view: 'pending' });
});

test('host log-show argv containing the token is not first paint', () => {
  assert.equal(
    parseBootReadyView('log show --predicate eventMessage CONTAINS "agent-up.ios.boot-ready"'),
    null,
  );
});

test('recovers first paint from simulator log show when host unified logs are empty', async () => {
  const guest = bootSimulatorLogShowCommand('UDID-27');
  assert.equal(guest.command, 'xcrun');
  assert.deepEqual(guest.args.slice(0, 5), ['simctl', 'spawn', 'UDID-27', 'log', 'show']);
  assert.equal(guest.args.includes('stream'), false);

  const calls = [];
  const shown = await readBootShowLogs({
    udid: 'UDID-27',
    exec: async (command, args) => {
      calls.push(command === 'xcrun' ? args.slice(0, 5).join(' ') : command);
      if (command === 'xcrun') {
        return { stdout: 'Agent-Up[1] agent-up.ios.boot-ready view=connect\n', stderr: '' };
      }
      return { stdout: 'log show --predicate agent-up.ios.boot-ready\n', stderr: '' };
    },
  });
  assert.equal(parseBootReadyView(shown), 'connect');
  assert.deepEqual(calls, ['log', 'simctl spawn UDID-27 log show']);
});

test('keeps the simctl launch pid on a first-paint timeout', () => {
  const text = formatLaunchFailureLog({
    error: new Error('Timed out after 180000ms waiting for the shipping iOS client to stay up through first paint.'),
    attempts: ['code=ETIMEDOUT'],
    pid: 61234,
  });
  assert.match(text, /^pid=61234\n/);
  assert.match(text, /Timed out after 180000ms/);
});

test('attaches Device Hub after install, then again if simctl launch hangs', () => {
  const source = fs.readFileSync(path.join(here, 'ios-boot-smoke.mjs'), 'utf8');
  const launchIosApp = source.slice(
    source.indexOf('export async function launchIosApp('),
    source.indexOf('async function main('),
  );
  const boot = launchIosApp.indexOf("['simctl', 'boot', udid]");
  const install = launchIosApp.indexOf("['simctl', 'install', udid, appDir]");
  const open = launchIosApp.indexOf('await openSimulatorForDevice(udid)');
  assert.ok(boot >= 0);
  assert.ok(install > boot);
  assert.ok(open > install);
  assert.match(launchIosApp, /onRetry:\s*\(\)\s*=>\s*openSimulatorForDevice\(udid\)/);
  assert.match(launchIosApp, /readBootShowLogs\(\{\s*udid\s*\}\)/);
  assert.match(launchIosApp, /formatLaunchFailureLog\(\{\s*error,\s*attempts,\s*pid: launched\?\.pid\s*\}\)/);
});

test('retries simctl launch after No such process instead of attaching stdout pipes', async () => {
  const error = new Error('Simulator device failed to launch net.themassiveone.agent-up.ios.\nNo such process');
  error.stderr = "Application launch did not return a process handle nor launch error.\nNo such process";
  assert.equal(isNoSuchProcessLaunchError(error), true);

  let attempts = 0;
  const exec = async (args, options) => {
    assert.equal(args.includes('--stdout=artifacts/ios-boot/stdout.txt'), false);
    assert.equal(Boolean(options?.timeout), true);
    attempts += 1;
    if (attempts === 1) throw error;
    return { stdout: 'net.themassiveone.agent-up.ios: 61234\n', stderr: '' };
  };
  const launched = await launchIosAppProcess('UDID', 'net.themassiveone.agent-up.ios', {
    exec,
    timeoutMs: 1_000,
    wait: async (_description, condition) => {
      let last;
      for (let i = 0; i < 3; i += 1) {
        last = await condition();
        if (last) return last;
      }
      throw new Error('did not get a pid');
    },
  });
  assert.equal(launched.pid, 61234);
  assert.equal(attempts, 2);
});

test('re-opens the simulator UI after a hung simctl launch', async () => {
  const retries = [];
  let attempts = 0;
  const error = new Error('Command failed: xcrun simctl launch');
  error.killed = true;
  const exec = async () => {
    attempts += 1;
    if (attempts === 1) throw error;
    return { stdout: 'net.themassiveone.agent-up.ios: 61234\n', stderr: '' };
  };
  const launched = await launchIosAppProcess('UDID', 'net.themassiveone.agent-up.ios', {
    exec,
    timeoutMs: 1_000,
    onRetry: async () => {
      retries.push('open');
    },
    wait: async (_description, condition) => {
      let last;
      for (let i = 0; i < 3; i += 1) {
        last = await condition();
        if (last) return last;
      }
      throw new Error('did not get a pid');
    },
  });
  assert.equal(launched.pid, 61234);
  assert.deepEqual(retries, ['open']);
});

test('retries simctl create after an Incompatible device error', async () => {
  const tried = [];
  const exec = async args => {
    tried.push(args[3]);
    if (String(args[3]).includes('iPhone-18')) {
      const error = new Error('Command failed: xcrun simctl create\nIncompatible device');
      error.stderr = 'Incompatible device';
      throw error;
    }
    return { stdout: 'UDID-16\n', stderr: '' };
  };
  const created = await createIos27Simulator(
    'boot',
    { identifier: 'com.apple.CoreSimulator.SimRuntime.iOS-27-2' },
    [
      { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro' },
      { identifier: 'com.apple.CoreSimulator.SimDeviceType.iPhone-16' },
    ],
    { exec },
  );
  assert.equal(created.udid, 'UDID-16');
  assert.deepEqual(tried, [
    'com.apple.CoreSimulator.SimDeviceType.iPhone-18-Pro',
    'com.apple.CoreSimulator.SimDeviceType.iPhone-16',
  ]);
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


test('boots the selected Xcode SDK runtime even when a newer runtime is installed', () => {
  const runtimes = [
    { name: 'iOS 27.2', version: '27.2', identifier: 'newer' },
    { name: 'iOS 27.1', version: '27.1', identifier: 'sdk' },
  ];
  const phones = [{ name: 'iPhone 18 Pro', identifier: 'phone' }];
  assert.equal(pickIos27LaunchTarget(runtimes, phones, { sdkVersion: '27.1' }).runtime.identifier, 'sdk');
  assert.throws(() => pickIos27LaunchTarget(runtimes, phones, { sdkVersion: '27.3' }), /matches the selected Xcode SDK/);
});
