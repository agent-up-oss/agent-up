import type { WorkspaceFileContent } from '../models/WorkspaceFiles';

/** The arithmetic and copy an editor page needs about its text. */
export function lineCount(text: string): number {
  let count = 1;
  for (let index = text.indexOf('\n'); index >= 0; index = text.indexOf('\n', index + 1)) count += 1;
  return count;
}

/** One number per line, for the gutter beside the editor. */
export function lineNumbers(count: number): string {
  return Array.from({ length: Math.max(1, count) }, (_, index) => String(index + 1)).join('\n');
}

export function caretLabel(text: string, caret: number): string {
  const index = Math.max(0, Math.min(caret, text.length));
  const before = text.slice(0, index);
  const line = lineCount(before);
  const column = index - before.lastIndexOf('\n');
  return `Ln ${line}, Col ${column}`;
}

/** Why a file shows no editor, or null when it does. */
export function fileNotice(file: WorkspaceFileContent | null): string | null {
  if (!file) return 'This file is no longer in the workspace.';
  if (file.content !== null) return null;
  return file.isTooLarge
    ? 'This file is more than the Server sends to a client.'
    : 'This is a binary file. Files shows text only.';
}

export type EditorState = {
  dirty: boolean;
  saving: boolean;
  canWrite: boolean;
  hasContent: boolean;
  error: string | null;
};

/** The footer's one line: saved, unsaved, saving, read only, or what failed. */
export function editorStateLabel(state: EditorState): string {
  if (state.error) return state.error;
  if (state.saving) return 'Saving…';
  if (state.dirty) return 'Unsaved changes';
  if (!state.canWrite && state.hasContent) return 'Read only. This sign-in cannot change files.';
  return 'Saved';
}

export function statusLabel(file: WorkspaceFileContent | null): string {
  return file?.status ?? 'Unchanged';
}

export function fileNameOf(path: string): string {
  return path.slice(path.lastIndexOf('/') + 1);
}

/**
 * Unsaved edits, kept outside the editor so a page that remounts - a phone sheet becoming a wide
 * page, or the reverse - finds the text it was holding. A draft belongs to the file version it was
 * opened at: once the file changes on the Server, the old draft no longer applies.
 */
export type FileDraftStore = {
  read(key: FileDraftKey, version: string): string | null;
  keep(key: FileDraftKey, version: string, text: string): void;
  forget(key: FileDraftKey): void;
};

/** Which file a draft is for, on which Server: two Servers can both have a workspace `main`. */
export type FileDraftKey = { server: string; workspaceId: string; path: string };

export function createFileDraftStore(): FileDraftStore {
  const drafts = new Map<string, { version: string; text: string }>();
  const id = (key: FileDraftKey) => JSON.stringify([key.server, key.workspaceId, key.path]);
  return {
    read: (key, version) => {
      const draft = drafts.get(id(key));
      return draft && draft.version === version ? draft.text : null;
    },
    keep: (key, version, text) => { drafts.set(id(key), { version, text }); },
    forget: key => { drafts.delete(id(key)); },
  };
}

/** The drafts the client's editors share. */
export const fileDrafts = createFileDraftStore();
