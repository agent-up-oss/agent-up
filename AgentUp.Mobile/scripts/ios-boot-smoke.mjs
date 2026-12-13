#!/usr/bin/env node
/**
 * Inspects and launches the shipping iOS client.
 *
 * Sign-in on iOS boots AgentUp.Mobile.E2E.App. The store archive builds an IPA and does not
 * launch it. This script is the missing proof: the compiled AgentUp.Mobile binary contains the
 * abort guard, and an iOS 27 simulator launch stays up through first paint.
 *
 * Every wait is a condition plus a deadline. A dead process or a SIGABRT report fails immediately
 * rather than sitting out the timeout.
 */
import { spawn } from 'node:child_process';
import { mkdirSync, readdirSync, readFileSync, writeFileSync, existsSync } from 'node:fs';
import { homedir } from 'node:os';
import { join, relative } from 'node:path';
import { fileURLToPath } from 'node:url';
import { createRequire } from 'node:module';
import { promisify } from 'node:util';
import { execFile as execFileCallback } from 'node:child_process';

const execFile = promisify(execFileCallback);
const require = createRequire(import.meta.url);
const { VOID_PATCHED_MARKER } = require('../plugins/withIosLaunchAbortGuards.js');
const { iosBundleId } = require('./mobile-expo-config.js');

const ROOT = fileURLToPath(new URL('../..', import.meta.url));
const MOBILE_ROOT = join(ROOT, 'AgentUp.Mobile');
const IOS_ROOT = join(MOBILE_ROOT, 'ios');
const DEFAULT_DERIVED_DATA = join(IOS_ROOT, 'build');
const BUNDLE_ID = iosBundleId;
const BOOT_READY = 'agent-up.ios.boot-ready';
const LAUNCH_TIMEOUT_MS = 180_000;
const POLL_MS = 250;

export class NeverGoingToHappen extends Error {}

export function findAbortGuardInApp(appDir, { readFile = readFileSync, walk = walkFiles } = {}) {
  const searched = [];
  for (const file of walk(appDir)) {
    searched.push(relative(appDir, file));
    let bytes;
    try {
      bytes = readFile(file);
    } catch {
      continue;
    }
    const text = Buffer.isBuffer(bytes) ? bytes.toString('latin1') : String(bytes);
    if (text.includes(VOID_PATCHED_MARKER)) {
      return { found: true, path: file, searched };
    }
  }
  return { found: false, path: null, searched };
}

export function inspectIosApp(appDir, io) {
  if (!appDir) {
    throw new Error('inspectIosApp needs the .app directory.');
  }
  const result = findAbortGuardInApp(appDir, io);
  if (result.found) {
    return result;
  }
  throw new Error(
    'The shipping iOS client is missing the void-TurboModule abort guard. Expo 58 linked the prebuilt React.xcframework instead of compiling RCTTurboModule.mm from source.',
  );
}

export function parseSimctlLaunchPid(output) {
  const match = String(output).match(/:\s*(\d+)\s*$/m);
  return match ? Number(match[1]) : null;
}

export function pickIos27Runtime(runtimes) {
  const matches = ios27Runtimes(runtimes);
  if (matches.length === 0) {
    throw new Error('No iOS 27 simulator runtime is installed. The TestFlight abort is iOS 27-only; macos-latest / iOS 26 cannot catch it.');
  }
  return rankIos27Runtimes(matches)[0];
}

export function pickIphoneDeviceType(deviceTypes) {
  const phones = iphoneDeviceTypes(deviceTypes);
  if (phones.length === 0) {
    throw new Error('No iPhone simulator device type is installed.');
  }
  return phones[0];
}

export function compatibleIphoneDeviceTypes(runtime, deviceTypes) {
  const phones = iphoneDeviceTypes(deviceTypes);
  const supported = runtime?.supportedDeviceTypes ?? [];
  if (supported.length === 0) {
    return phones;
  }
  const ids = new Set(supported.map(type => type.identifier));
  return phones.filter(type => ids.has(type.identifier));
}

export function pickIos27LaunchTarget(runtimes, deviceTypes, { sdkVersion } = {}) {
  const installed = ios27Runtimes(runtimes);
  // Hosted images can carry a newer runtime beside the selected Xcode SDK.
  // Boot the runtime this toolchain targets, rather than whichever sorts newest.
  const sdk = String(sdkVersion ?? '').trim().split('.').slice(0, 2).join('.');
  const matches = sdk
    ? installed.filter(runtime => String(runtime.version).split('.').slice(0, 2).join('.') === sdk)
    : installed;
  if (sdk && matches.length === 0) {
    throw new Error(`No iOS 27 simulator runtime matches the selected Xcode SDK ${sdk}.`);
  }
  if (matches.length === 0) {
    throw new Error('No iOS 27 simulator runtime is installed. The TestFlight abort is iOS 27-only; macos-latest / iOS 26 cannot catch it.');
  }
  for (const runtime of rankIos27Runtimes(matches)) {
    const phones = compatibleIphoneDeviceTypes(runtime, deviceTypes);
    if (phones.length > 0) {
      return { runtime, deviceTypes: phones };
    }
  }
  throw new Error('No iPhone simulator device type is compatible with an iOS 27 runtime.');
}

export function isIncompatibleDeviceError(error) {
  const text = `${error?.message ?? ''}\n${error?.stderr ?? ''}\n${error?.stdout ?? ''}`;
  return /Incompatible device/i.test(text);
}

export function isNoSuchProcessLaunchError(error) {
  const text = `${error?.message ?? ''}\n${error?.stderr ?? ''}\n${error?.stdout ?? ''}`;
  return /No such process/i.test(text) || /did not return a process handle/i.test(text);
}

export const BOOT_LOG_PREDICATE = `eventMessage CONTAINS "${BOOT_READY}" OR eventMessage CONTAINS "RCTTurboModule" OR eventMessage CONTAINS "Exception thrown while invoking" OR eventMessage CONTAINS "SIGABRT"`;
export const BOOT_LOG_SHOW_LAST = '5m';
export const BOOT_LOG_SHOW_INTERVAL_MS = 5_000;
export const LOG_STREAM_DROPPED = 'Messages dropped during live streaming';

export function bootLogStreamCommand() {
  // Host `log stream`, not `simctl spawn log`. A long-running simctl spawn holds the
  // per-device lock, so the following `simctl launch` never returns a process handle.
  return {
    command: 'log',
    args: ['stream', '--level', 'debug', '--style', 'compact', '--predicate', BOOT_LOG_PREDICATE],
  };
}

export function bootLogShowCommand({ last = BOOT_LOG_SHOW_LAST } = {}) {
  // Hosted macOS `log stream` drops events. Apple's own banner tells us to
  // recover them with `log show`. Include info/debug so RCTLog console lines match
  // the live stream's `--level debug`.
  return {
    command: 'log',
    args: [
      'show',
      '--style',
      'compact',
      '--info',
      '--debug',
      '--last',
      last,
      '--predicate',
      BOOT_LOG_PREDICATE,
    ],
  };
}

export function bootSimulatorLogShowCommand(udid, { last = BOOT_LOG_SHOW_LAST } = {}) {
  if (!udid) {
    throw new Error('bootSimulatorLogShowCommand needs a simulator udid.');
  }
  // One-shot `simctl spawn log show`, not a long-running stream. A stream holds
  // the per-device lock so `simctl launch` never returns a pid; this runs only
  // after launch, and returns so later `simctl io` / shutdown can proceed.
  return {
    command: 'xcrun',
    args: [
      'simctl',
      'spawn',
      udid,
      'log',
      'show',
      '--style',
      'compact',
      '--info',
      '--debug',
      '--last',
      last,
      '--predicate',
      BOOT_LOG_PREDICATE,
    ],
  };
}

export function logStreamDroppedEvents(text) {
  return String(text ?? '').includes(LOG_STREAM_DROPPED);
}

export function mergeBootLogs(...parts) {
  return parts.map(part => String(part ?? '')).filter(part => part.length > 0).join('\n');
}

export function shouldRefreshBootShowLogs(lastShowAt, now, intervalMs = BOOT_LOG_SHOW_INTERVAL_MS) {
  return lastShowAt === 0 || now - lastShowAt >= intervalMs;
}

async function runLogShow(exec, cmd) {
  try {
    const result = await exec(cmd.command, cmd.args, {
      encoding: 'utf8',
      timeout: 20_000,
      maxBuffer: 8 * 1024 * 1024,
    });
    return `${result.stdout ?? ''}\n${result.stderr ?? ''}`;
  } catch (cause) {
    return `${cause?.stdout ?? ''}\n${cause?.stderr ?? ''}`;
  }
}

export async function readBootShowLogs({ exec = execFile, last = BOOT_LOG_SHOW_LAST, udid } = {}) {
  const host = await runLogShow(exec, bootLogShowCommand({ last }));
  if (!udid) {
    return host;
  }
  const guest = await runLogShow(exec, bootSimulatorLogShowCommand(udid, { last }));
  return mergeBootLogs(host, guest);
}

export function formatLaunchFailureLog({ error, attempts, pid } = {}) {
  const pidLine = Number.isInteger(pid) && pid > 0 ? `pid=${pid}\n` : '';
  const detail = error instanceof Error ? error.message : String(error ?? '');
  const recorded = (attempts ?? []).join('\n---\n');
  return `${pidLine}${detail}\n${recorded}\n`;
}

export function simulatorUiCandidates(developerDir) {
  const dir = String(developerDir ?? '').trim();
  const xcodeContents = join(dir, '..');
  // Xcode 27 replaced Simulator.app with DeviceHub.app and moved it out of Developer/.
  return [
    { path: join(xcodeContents, 'Applications', 'DeviceHub.app'), processName: 'DeviceHub' },
    { path: join(dir, 'Applications', 'Simulator.app'), processName: 'Simulator' },
    { path: join(xcodeContents, 'Applications', 'Simulator.app'), processName: 'Simulator' },
  ];
}

export function resolveSimulatorUiApp(developerDir, { exists = existsSync } = {}) {
  const match = simulatorUiCandidates(developerDir).find(candidate => exists(candidate.path));
  if (!match) {
    throw new Error(
      `No Device Hub or Simulator app under ${developerDir}. Xcode 27 ships DeviceHub.app at Contents/Applications.`,
    );
  }
  return match;
}

export function formatLaunchAttempt(cause) {
  return [
    `code=${cause?.code ?? ''}`,
    `killed=${Boolean(cause?.killed)}`,
    `message=${cause?.message ?? ''}`,
    `stderr=${cause?.stderr ?? ''}`,
    `stdout=${cause?.stdout ?? ''}`,
  ].join(' ');
}

export async function simulatorUiIsRunning(processName, { exec = execFile } = {}) {
  try {
    await exec('pgrep', ['-x', processName], { encoding: 'utf8' });
    return true;
  } catch {
    return false;
  }
}

export async function openSimulatorForDevice(udid, {
  developerDir,
  exists = existsSync,
  execOpen = args => execFile('open', args, { encoding: 'utf8' }),
  isRunning,
  wait = waitFor,
} = {}) {
  const dir = String(developerDir ?? (await execXcrun(['xcode-select', '-p'])).stdout).trim();
  const app = resolveSimulatorUiApp(dir, { exists });
  await execOpen(['-a', app.path, '--args', '-CurrentDeviceUDID', udid]);
  const running = isRunning ?? (() => simulatorUiIsRunning(app.processName));
  await wait('the simulator UI to be running', running, { timeoutMs: 60_000 });
  return app;
}

export async function launchIosAppProcess(udid, bundleId, {
  exec = execXcrun,
  timeoutMs = 180_000,
  attemptTimeoutMs = 45_000,
  wait = waitFor,
  attempts,
  onRetry,
} = {}) {
  const recorded = attempts ?? [];
  const launched = await wait('simctl launch to return a pid', async () => {
    try {
      const result = await exec(['simctl', 'launch', udid, bundleId], { timeout: attemptTimeoutMs });
      const output = `${result.stdout ?? ''}\n${result.stderr ?? ''}`;
      const pid = parseSimctlLaunchPid(output);
      if (pid) return { pid, output };
      const missingPid = new Error(`simctl launch did not print a pid: ${output}`);
      recorded.push(formatLaunchAttempt(missingPid));
      if (onRetry) await onRetry(missingPid);
      return false;
    } catch (cause) {
      recorded.push(formatLaunchAttempt(cause));
      if (isNoSuchProcessLaunchError(cause) || cause?.code === 'ETIMEDOUT' || cause?.killed) {
        if (onRetry) await onRetry(cause);
        return false;
      }
      throw cause;
    }
  }, { timeoutMs });
  return { ...launched, attempts: recorded };
}

export function launchIosAppConsole(udid, bundleId, {
  spawnProcess = spawn,
  timeoutMs = 45_000,
  onData = () => {},
  onProcess = () => {},
} = {}) {
  // --console-pty attaches the app's console. Give simctl itself a terminal too:
  // with piped stdout it buffers its PID receipt until the attachment exits.
  // macOS script forwards the terminal output while simctl remains attached.
  return new Promise((resolve, reject) => {
    const child = spawnProcess('script', ['-q', '/dev/null', 'xcrun', 'simctl', 'launch', '--console-pty', udid, bundleId], {
      // macOS script rejects Node's socket-backed pipe stdin with tcgetattr.
      // /dev/null works, but its EOT echo may prefix the receipt with backspaces.
      stdio: ['ignore', 'pipe', 'pipe'],
    });
    onProcess(child);
    let output = '';
    let settled = false;
    const finish = (error, value) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (error) reject(error);
      else resolve(value);
    };
    const timer = setTimeout(() => {
      child.kill('SIGTERM');
      finish(Object.assign(new Error(`simctl console launch timed out: ${output}`), { code: 'ETIMEDOUT' }));
    }, timeoutMs);
    const receive = chunk => {
      onData(chunk);
      if (settled) return;
      output += String(chunk);
      const receipt = output.match(new RegExp(`(?:^|[\\r\\n\\b])${bundleId.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')}:\\s*(\\d+)\\s*$`, 'm'));
      if (receipt) finish(null, { stdout: `${bundleId}: ${receipt[1]}\n`, stderr: '' });
    };
    child.stdout.on('data', receive);
    child.stderr.on('data', receive);
    child.on('error', error => finish(error));
    child.on('close', code => finish(new Error(`simctl console exited (${code}) before a launch receipt: ${output}`)));
  });
}

export async function createIos27Simulator(deviceName, runtime, deviceTypes, { exec = execXcrun } = {}) {
  let lastError;
  for (const deviceType of deviceTypes ?? []) {
    try {
      const { stdout } = await exec(['simctl', 'create', deviceName, deviceType.identifier, runtime.identifier]);
      return { udid: String(stdout ?? '').trim() || deviceName, deviceType };
    } catch (cause) {
      lastError = cause;
      if (!isIncompatibleDeviceError(cause)) {
        throw cause;
      }
    }
  }
  const tried = (deviceTypes ?? []).map(type => type.identifier).join(', ') || 'none';
  const detail = lastError instanceof Error ? lastError.message : String(lastError ?? '');
  throw new Error(`No compatible iPhone simulator could be created for ${runtime?.identifier}. Tried: ${tried}. ${detail}`);
}

export function readCrashReports(directories, { readFile = readFileSync, list = safeList } = {}) {
  const reports = [];
  for (const directory of directories) {
    for (const name of list(directory)) {
      if (!/\.(crash|ips|diag)$/i.test(name)) continue;
      const path = join(directory, name);
      let body = '';
      try {
        body = readFile(path, 'utf8');
      } catch {
        continue;
      }
      reports.push({ fileName: name, body, path });
    }
  }
  return reports;
}

export function parseBootReadyView(text) {
  const match = String(text).match(/agent-up\.ios\.boot-ready view=(pending|connect|workspace-handoff)\b/);
  return match ? match[1] : null;
}

export function pidIsAlive(pid, { probe } = {}) {
  if (!Number.isInteger(pid) || pid <= 0) {
    return false;
  }
  const check = probe ?? (value => {
    process.kill(value, 0);
    return true;
  });
  try {
    return Boolean(check(pid));
  } catch {
    return false;
  }
}

export function evaluateLaunchObservation({ logs, pidAlive, crashes }) {
  for (const crash of crashes ?? []) {
    const haystack = `${crash.fileName}\n${crash.body}`;
    if (!/AgentUp|Agent-Up|net\.themassiveone\.agent-up/i.test(haystack)) continue;
    if (/SIGABRT|RCTTurboModule|performVoidMethodInvocation/i.test(crash.body)) {
      return { ok: false, fatal: true, reason: `The shipping iOS client aborted (${crash.fileName}).` };
    }
    return { ok: false, fatal: true, reason: `The shipping iOS client crashed (${crash.fileName}).` };
  }
  const view = parseBootReadyView(logs ?? '');
  const painted = view !== null;
  if (!pidAlive) {
    return {
      ok: false,
      fatal: true,
      reason: painted
        ? 'The shipping iOS client died after first paint.'
        : 'The shipping iOS client died before first paint.',
    };
  }
  if (painted) return { ok: true, view };
  return { ok: false, fatal: false };
}

export function resolveIosXcode(iosRoot = IOS_ROOT, { list = safeList } = {}) {
  const workspaces = list(iosRoot).filter(name => name.endsWith('.xcworkspace') && name !== 'Pods.xcworkspace');
  const projects = list(iosRoot).filter(name => name.endsWith('.xcodeproj'));
  if (workspaces.length !== 1) {
    throw new Error(`Need exactly one Xcode workspace under ${iosRoot}, found: ${workspaces.join(', ') || 'none'}`);
  }
  if (projects.length !== 1) {
    throw new Error(`Need exactly one Xcode project under ${iosRoot}, found: ${projects.join(', ') || 'none'}`);
  }
  return {
    workspace: join(iosRoot, workspaces[0]),
    scheme: projects[0].replace(/\.xcodeproj$/, ''),
  };
}

export function findBuiltApp(productsDir, { list = safeList } = {}) {
  const apps = list(productsDir).filter(name => name.endsWith('.app'));
  if (apps.length !== 1) {
    throw new Error(`Need exactly one .app under ${productsDir}, found: ${apps.join(', ') || 'none'}`);
  }
  return join(productsDir, apps[0]);
}

export async function waitFor(description, condition, { timeoutMs = LAUNCH_TIMEOUT_MS, intervalMs = POLL_MS, now = Date.now, pause = pauseMs } = {}) {
  const deadline = now() + timeoutMs;
  let lastError;
  while (now() < deadline) {
    try {
      const value = await condition();
      if (value) return value;
    } catch (cause) {
      if (cause instanceof NeverGoingToHappen) throw cause;
      lastError = cause;
    }
    await pause(intervalMs);
  }
  const detail = lastError ? ` Last error: ${lastError instanceof Error ? lastError.message : String(lastError)}` : '';
  throw new Error(`Timed out after ${timeoutMs}ms waiting for ${description}.${detail}`);
}

function ios27Runtimes(runtimes) {
  return (runtimes ?? []).filter(runtime => {
    if (runtime.isAvailable === false) return false;
    const name = String(runtime.name ?? '');
    const version = String(runtime.version ?? '');
    return /^iOS\s+27(\.|$)/.test(name) || /^27\./.test(version);
  });
}

function rankIos27Runtimes(runtimes) {
  return [...runtimes].sort((a, b) => {
    const version = String(b.version).localeCompare(String(a.version), 'en', { numeric: true });
    if (version !== 0) return version;
    return String(a.identifier ?? '').length - String(b.identifier ?? '').length;
  });
}

function iphoneDeviceTypes(deviceTypes) {
  return (deviceTypes ?? [])
    .filter(type => String(type.name ?? '').startsWith('iPhone'))
    .sort((a, b) => deviceTypeRank(b.name) - deviceTypeRank(a.name));
}

function deviceTypeRank(name) {
  const parts = String(name).split(/\s+/).map(part => Number.parseInt(part, 10)).filter(Number.isFinite);
  return parts.reduce((sum, part) => sum * 100 + part, 0);
}

function walkFiles(directory) {
  const files = [];
  const stack = [directory];
  while (stack.length > 0) {
    const current = stack.pop();
    let entries;
    try {
      entries = readdirSync(current, { withFileTypes: true });
    } catch {
      continue;
    }
    for (const entry of entries) {
      const path = join(current, entry.name);
      if (entry.isDirectory()) stack.push(path);
      else if (entry.isFile()) files.push(path);
    }
  }
  return files;
}

function safeList(directory) {
  try {
    return readdirSync(directory);
  } catch {
    return [];
  }
}

function pauseMs(ms) {
  return new Promise(resolve => setTimeout(resolve, ms));
}

function readCaptured(path) {
  try {
    return existsSync(path) ? readFileSync(path, 'utf8') : '';
  } catch {
    return '';
  }
}

async function execXcrun(args, options = {}) {
  const { stdout, stderr } = await execFile('xcrun', args, { encoding: 'utf8', maxBuffer: 16 * 1024 * 1024, ...options });
  return { stdout: stdout ?? '', stderr: stderr ?? '' };
}

export async function launchIosApp(appDir, {
  artifactsDir,
  bundleId = BUNDLE_ID,
  timeoutMs = LAUNCH_TIMEOUT_MS,
} = {}) {
  if (process.platform !== 'darwin') {
    throw new Error('Launching the iOS client needs macOS with simctl.');
  }
  inspectIosApp(appDir);
  mkdirSync(artifactsDir, { recursive: true });

  const runtimes = JSON.parse((await execXcrun(['simctl', 'list', 'runtimes', '--json'])).stdout).runtimes;
  const deviceTypes = JSON.parse((await execXcrun(['simctl', 'list', 'devicetypes', '--json'])).stdout).devicetypes;
  const sdkVersion = (await execXcrun(['--sdk', 'iphonesimulator', '--show-sdk-version'])).stdout.trim();
  const target = pickIos27LaunchTarget(runtimes, deviceTypes, { sdkVersion });
  const deviceName = `agent-up-boot-${process.pid}`;
  writeFileSync(
    join(artifactsDir, 'simulator.txt'),
    [
      `sdk=${sdkVersion}`,
      `runtime=${target.runtime.identifier}`,
      `candidates=${target.deviceTypes.map(type => type.identifier).join(',')}`,
    ].join('\n') + '\n',
  );
  let udid;
  let launched;
  const created = await createIos27Simulator(deviceName, target.runtime, target.deviceTypes);
  udid = created.udid;
  writeFileSync(
    join(artifactsDir, 'simulator.txt'),
    `sdk=${sdkVersion}\nruntime=${target.runtime.identifier}\ndevice=${created.deviceType.identifier}\nudid=${udid}\n`,
  );
  const logPath = join(artifactsDir, 'sim.log');
  writeFileSync(logPath, '');
  const launchLog = join(artifactsDir, 'launch.txt');
  const attempts = [];
  let logProcess;
  let consoleProcess;
  const consolePath = join(artifactsDir, 'console.txt');
  writeFileSync(consolePath, '');
  try {
    await execXcrun(['simctl', 'boot', udid]);
    await execXcrun(['simctl', 'bootstatus', udid, '-b']);
    await execXcrun(['simctl', 'install', udid, appDir]);
    // simctl boot leaves SpringBoard on a framebuffer. Hosted Xcode 27 does not return a
    // process handle from simctl launch until Device Hub (not Simulator.app) is attached
    // to a booted device. Opening it before bootstatus races: Device Hub is running and
    // the screenshot is a black status bar with no home screen.
    await openSimulatorForDevice(udid);
    await execXcrun(['simctl', 'bootstatus', udid, '-b']);
    const logStream = bootLogStreamCommand();
    logProcess = spawn(logStream.command, logStream.args, { stdio: ['ignore', 'pipe', 'pipe'] });
    logProcess.stdout.on('data', chunk => {
      writeFileSync(logPath, chunk, { flag: 'a' });
    });
    logProcess.stderr.on('data', chunk => {
      writeFileSync(logPath, chunk, { flag: 'a' });
    });
    await waitFor('the simulator log stream to start', async () => Boolean(logProcess.pid), { timeoutMs: 15_000 });

    launched = await launchIosAppProcess(udid, bundleId, {
      attempts,
      exec: (_args, options) => launchIosAppConsole(udid, bundleId, {
        timeoutMs: options.timeout,
        onData: chunk => writeFileSync(consolePath, chunk, { flag: 'a' }),
        onProcess: child => { consoleProcess = child; },
      }),
      onRetry: () => openSimulatorForDevice(udid),
    });
    writeFileSync(launchLog, `${launched.output}\npid=${launched.pid}\n`);

    const crashDirs = [
      join(homedir(), 'Library', 'Logs', 'CoreSimulator', udid, 'DiagnosticReports'),
      join(homedir(), 'Library', 'Logs', 'DiagnosticReports'),
    ];
    const showLogPath = join(artifactsDir, 'log-show.txt');
    let lastShowAt = 0;
    let shownLogs = '';
    const refreshShownLogs = async () => {
      const now = Date.now();
      if (!shouldRefreshBootShowLogs(lastShowAt, now)) {
        return shownLogs;
      }
      lastShowAt = now;
      shownLogs = await readBootShowLogs({ udid });
      writeFileSync(showLogPath, shownLogs);
      return shownLogs;
    };
    const observeLaunch = async () => evaluateLaunchObservation({
      // Check the direct console first. Unified log collection can fail or take
      // tens of seconds on hosted simulators even when the app is healthy.
      logs: mergeBootLogs(readCaptured(consolePath), readCaptured(logPath),
        parseBootReadyView(readCaptured(consolePath)) ? '' : await refreshShownLogs()),
      pidAlive: pidIsAlive(launched.pid),
      crashes: readCrashReports(crashDirs),
    });
    const verdict = await waitFor('the shipping iOS client to stay up through first paint', async () => {
      const observation = await observeLaunch();
      if (observation.ok) return observation;
      if (observation.fatal) throw new NeverGoingToHappen(observation.reason);
      return false;
    }, { timeoutMs });

    writeFileSync(join(artifactsDir, 'boot-ready.txt'), `${verdict.view}\n`);
    return { udid, pid: launched.pid, view: verdict.view };
  } catch (error) {
    writeFileSync(launchLog, formatLaunchFailureLog({ error, attempts, pid: launched?.pid }));
    try {
      writeFileSync(join(artifactsDir, 'log-show.txt'), await readBootShowLogs({ udid }));
    } catch {
      // Host and simulator `log show` are evidence, not required to report the launch failure.
    }
    if (udid) {
      try {
        await execXcrun(['simctl', 'io', udid, 'screenshot', join(artifactsDir, 'boot.png')]);
      } catch {
        // The simulator may already be gone; the log and crash reports are the useful evidence.
      }
    }
    throw error;
  } finally {
    if (consoleProcess && !consoleProcess.killed) consoleProcess.kill('SIGTERM');
    if (logProcess && !logProcess.killed) logProcess.kill('SIGTERM');
    if (udid) {
      try {
        await execXcrun(['simctl', 'shutdown', udid]);
      } catch {
        // Already off.
      }
      try {
        await execXcrun(['simctl', 'delete', udid]);
      } catch {
        // Already deleted.
      }
    }
  }
}

async function main(argv) {
  const [command, ...rest] = argv;
  if (command === 'print-xcode') {
    const { workspace, scheme } = resolveIosXcode();
    const products = join(DEFAULT_DERIVED_DATA, 'Build', 'Products', 'Release-iphonesimulator');
    process.stdout.write(`workspace=${workspace}\n`);
    process.stdout.write(`scheme=${scheme}\n`);
    process.stdout.write(`derivedData=${DEFAULT_DERIVED_DATA}\n`);
    process.stdout.write(`products=${products}\n`);
    process.stdout.write(`bundleId=${BUNDLE_ID}\n`);
    return;
  }
  if (command === 'print-app') {
    const products = rest[0] || join(DEFAULT_DERIVED_DATA, 'Build', 'Products', 'Release-iphonesimulator');
    process.stdout.write(`${findBuiltApp(products)}\n`);
    return;
  }
  if (command === 'inspect') {
    const result = inspectIosApp(rest[0]);
    process.stdout.write(`abort-guard: ${relative(rest[0], result.path)}\n`);
    return;
  }
  if (command === 'launch') {
    const artifactsFlag = rest.indexOf('--artifacts');
    const artifactsDir = artifactsFlag >= 0 ? rest[artifactsFlag + 1] : join(ROOT, 'artifacts', 'ios-boot');
    const result = await launchIosApp(rest[0], { artifactsDir });
    process.stdout.write(`booted view=${result.view} pid=${result.pid} udid=${result.udid}\n`);
    return;
  }
  throw new Error('Usage: ios-boot-smoke.mjs print-xcode | print-app [products] | inspect <app> | launch <app> [--artifacts dir]');
}

const invoked = process.argv[1] && fileURLToPath(import.meta.url) === process.argv[1];
if (invoked) {
  main(process.argv.slice(2)).catch(error => {
    console.error(error instanceof Error ? error.message : error);
    process.exit(1);
  });
}
