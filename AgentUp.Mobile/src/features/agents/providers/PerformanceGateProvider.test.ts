import assert from 'node:assert/strict';
import { test } from 'node:test';
import { allowedMicroseconds, gateFailure, trimmedMean } from './PerformanceGateProvider';

test('the trimmed mean drops the slowest and fastest samples before averaging', () => {
  assert.equal(trimmedMean([1, 10, 10, 10, 500], 1), 10);
  assert.throws(() => trimmedMean([1, 2], 1), /no samples/);
});

test('a benchmark fails only past its baseline times its tolerance', () => {
  const limit = { meanMicroseconds: 20, maxTimeRatio: 2.5 };
  assert.equal(allowedMicroseconds(limit), 50);
  assert.equal(gateFailure('groupTranscript1000', 50, limit), null);
  assert.equal(gateFailure('groupTranscript1000', 50.5, limit), 'groupTranscript1000 mean 50.5 us exceeds 50.0 us');
});
