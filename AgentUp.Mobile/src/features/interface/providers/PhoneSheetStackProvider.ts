import { memberSheetLayers, type CommandCenterSection } from './CommandCenterSceneProvider';

/**
 * The phone command center's sheets, one slot per stack depth. A first presentation slides the
 * covering sheet up. Switching that covering sheet to another page — another file, another task,
 * or a member's task under Tasks — loads the new page in the same sheet and replaces the stack
 * under it, with no open or close animation.
 */

export type PhoneSheetBase =
  | { kind: 'member'; workspaceId: string }
  | { kind: 'repo'; id: string };

export type PhoneSheetCover =
  | { kind: 'file'; path: string }
  | { kind: 'application'; name: string }
  | { kind: 'task'; id: string };

export type PhoneSheetStack = {
  base: PhoneSheetBase | null;
  cover: PhoneSheetCover | null;
};

export type SheetAppear = 'animated' | 'open';

export type PhoneSheetStackInput = {
  phone: boolean;
  nav: 0 | 1 | 2;
  openWorkspaceId: string | null;
  openRepoId: string | null;
  openTask: string | null;
  section: CommandCenterSection;
  openFile?: string | null;
  applicationName?: string;
};

/** Which sheets the current command-center state draws on a phone. Wider than a phone, none. */
export function phoneSheetStack(input: PhoneSheetStackInput): PhoneSheetStack {
  if (!input.phone) return { base: null, cover: null };
  if (input.openWorkspaceId) {
    const layers = memberSheetLayers(input.section, true);
    return {
      base: { kind: 'member', workspaceId: input.openWorkspaceId },
      cover: phoneMemberCover(layers.inner, input.openFile ?? null, input.applicationName ?? ''),
    };
  }
  if (input.nav === 1 && input.openRepoId) {
    return {
      base: { kind: 'repo', id: input.openRepoId },
      cover: input.openTask ? { kind: 'task', id: input.openTask } : null,
    };
  }
  return { base: null, cover: null };
}

function phoneMemberCover(
  inner: 'application' | 'file' | null,
  openFile: string | null,
  applicationName: string,
): PhoneSheetCover | null {
  if (inner === 'file') return openFile ? { kind: 'file', path: openFile } : null;
  if (inner === 'application') return { kind: 'application', name: applicationName };
  return null;
}

/**
 * How a slot arrives when it is newly occupied. A slot that already held a sheet keeps that
 * instance; if it remounts, it stays open so a content swap is not an open animation.
 *
 * A push from nothing, or a new covering sheet over the same base, slides only the new top up.
 * Sheets inserted under that top, and every replace of an already-covering stack, appear open.
 */
export function sheetSlotAppear(
  previous: PhoneSheetStack,
  next: PhoneSheetStack,
  slot: 'base' | 'cover',
): SheetAppear {
  const nextLayer = slot === 'base' ? next.base : next.cover;
  if (nextLayer === null) return 'open';
  const previousLayer = slot === 'base' ? previous.base : previous.cover;
  if (previousLayer !== null) return 'open';
  if (!isSheetPush(previous, next)) return 'open';
  return slot === coveringSlot(next) ? 'animated' : 'open';
}

/** A new sheet on top of the current stack, not a jump to a different stack. */
export function isSheetPush(previous: PhoneSheetStack, next: PhoneSheetStack): boolean {
  if (previous.base === null && next.base !== null) return true;
  return sameBase(previous.base, next.base) && previous.cover === null && next.cover !== null;
}

function coveringSlot(stack: PhoneSheetStack): 'none' | 'base' | 'cover' {
  if (stack.cover) return 'cover';
  if (stack.base) return 'base';
  return 'none';
}

function sameBase(left: PhoneSheetBase | null, right: PhoneSheetBase | null): boolean {
  if (left === null || right === null) return left === right;
  if (left.kind === 'member' && right.kind === 'member') return left.workspaceId === right.workspaceId;
  if (left.kind === 'repo' && right.kind === 'repo') return left.id === right.id;
  return false;
}
