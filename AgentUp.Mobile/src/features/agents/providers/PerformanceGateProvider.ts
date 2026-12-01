/** A benchmark's stored baseline: its mean, and how far past it a run may go before it fails. */
export type PerformanceLimit = { meanMicroseconds: number; maxTimeRatio: number };

/**
 * The mean of timing samples with the slowest and fastest `trim` of each end dropped, so one
 * stall of the runner or one warm cache does not decide the gate.
 */
export function trimmedMean(samples: number[], trim: number): number {
  const sorted = [...samples].sort((left, right) => left - right);
  const kept = sorted.slice(trim, sorted.length - trim);
  if (kept.length === 0) throw new Error('Trimming left no samples to average.');
  return kept.reduce((sum, value) => sum + value, 0) / kept.length;
}

/** The highest mean a benchmark may report: its baseline times the declared tolerance. */
export function allowedMicroseconds(limit: PerformanceLimit): number {
  return limit.meanMicroseconds * limit.maxTimeRatio;
}

/** Why a benchmark fails the gate, or null when its mean is within what its baseline allows. */
export function gateFailure(name: string, mean: number, limit: PerformanceLimit): string | null {
  const allowed = allowedMicroseconds(limit);
  return mean > allowed ? `${name} mean ${mean.toFixed(1)} us exceeds ${allowed.toFixed(1)} us` : null;
}
