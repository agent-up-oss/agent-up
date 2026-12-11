import { spawnSync } from 'node:child_process';
import { fileURLToPath } from 'node:url';

// Keep this digest aligned with ForgejoLiveHost.Image; the regression test checks it.
export const forgejoImage = 'data.forgejo.org/forgejo/forgejo:11.0.6@sha256:71c020a9fb01593d5c9fbf2700b3b11dccc5d9e01f9a2b7dbb1d1f7ebb9cb58e';

export function transientPullFailure(result) {
  const output = `${result.stdout ?? ''}\n${result.stderr ?? ''}`;
  return result.error?.code === 'ETIMEDOUT'
    || /\b(?:429|5\d{2})\b|too many requests|TLS handshake timeout|i\/o timeout|connection reset|temporary failure in name resolution|no such host|unexpected EOF/i.test(output);
}

export async function pullForgejoImage({
  run = args => spawnSync('docker', args, { encoding: 'utf8', timeout: 60_000, maxBuffer: 8 * 1024 * 1024 }),
  pause = ms => new Promise(resolve => setTimeout(resolve, ms)),
  log = message => console.log(message),
} = {}) {
  // The exact digest must already exist; an unrelated tag is never a substitute.
  const existing = run(['image', 'inspect', forgejoImage]);
  if (existing.status === 0) return 0;
  for (let attempt = 1; attempt <= 5; attempt++) {
    log(`Forgejo image pull ${attempt}/5: ${forgejoImage}`);
    const result = run(['pull', forgejoImage]);
    log(`${result.stdout ?? ''}${result.stderr ?? ''}${result.error ? `\n${result.error.message}` : ''}`);
    if (result.status === 0) return 0;
    if (attempt === 5 || !transientPullFailure(result)) return result.status || 1;
    await pause(5_000 * 2 ** (attempt - 1));
  }
  return 1;
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  process.exitCode = await pullForgejoImage();
}
