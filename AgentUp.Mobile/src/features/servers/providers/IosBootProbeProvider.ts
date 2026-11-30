import type { RootIndexView } from './RootLaunchProvider';

export const IOS_BOOT_READY_TOKEN = 'agent-up.ios.boot-ready';
export const IOS_BOOT_READY_VIEWS = ['pending', 'connect', 'workspace-handoff'] as const;

export type IosBootReadyView = (typeof IOS_BOOT_READY_VIEWS)[number];

export type IosBootCrashKind = 'abort' | 'other';

export type IosBootObservation = {
  logs: string;
  pidAlive: boolean;
  crashes: Array<{ fileName: string; body: string }>;
};

export type IosBootVerdict =
  | { ok: true; view: IosBootReadyView }
  | { ok: false; fatal: true; reason: string }
  | { ok: false; fatal: false };

export function iosBootReadyLine(view: RootIndexView): string {
  return `${IOS_BOOT_READY_TOKEN} view=${view}`;
}

export function parseIosBootReadyView(text: string): IosBootReadyView | null {
  const match = text.match(/agent-up\.ios\.boot-ready view=(pending|connect|workspace-handoff)\b/);
  return match ? (match[1] as IosBootReadyView) : null;
}

export function emitIosBootReady(view: RootIndexView): void {
  const line = iosBootReadyLine(view);
  // RCTLog maps both onto the process stderr simctl --stderr captures. The boot
  // job must not depend on a unified-log predicate that filters by process name.
  console.log(line);
  console.warn(line);
}

export function classifyIosBootCrash(fileName: string, body: string): IosBootCrashKind | null {
  const haystack = `${fileName}\n${body}`;
  if (!/AgentUp|Agent-Up|net\.themassiveone\.agent-up/i.test(haystack)) {
    return null;
  }
  if (/SIGABRT|RCTTurboModule|performVoidMethodInvocation/i.test(body)) {
    return 'abort';
  }
  return 'other';
}

export function evaluateIosBootObservation(observation: IosBootObservation): IosBootVerdict {
  for (const crash of observation.crashes) {
    const kind = classifyIosBootCrash(crash.fileName, crash.body);
    if (kind === 'abort') {
      return {
        ok: false,
        fatal: true,
        reason: `The shipping iOS client aborted (${crash.fileName}).`,
      };
    }
    if (kind === 'other') {
      return {
        ok: false,
        fatal: true,
        reason: `The shipping iOS client crashed (${crash.fileName}).`,
      };
    }
  }

  const view = parseIosBootReadyView(observation.logs);
  const painted = view !== null;
  if (!observation.pidAlive) {
    return {
      ok: false,
      fatal: true,
      reason: painted
        ? 'The shipping iOS client died after first paint.'
        : 'The shipping iOS client died before first paint.',
    };
  }
  if (painted) {
    return { ok: true, view };
  }
  return { ok: false, fatal: false };
}
