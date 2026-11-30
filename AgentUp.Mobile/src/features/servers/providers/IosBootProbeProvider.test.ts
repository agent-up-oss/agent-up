import assert from 'node:assert/strict';
import test from 'node:test';
import {
  classifyIosBootCrash,
  evaluateIosBootObservation,
  iosBootReadyLine,
  parseIosBootReadyView,
} from './IosBootProbeProvider';

test('formats a boot-ready line the simulator log wait can parse', () => {
  assert.equal(iosBootReadyLine('connect'), 'agent-up.ios.boot-ready view=connect');
  assert.equal(parseIosBootReadyView('noise agent-up.ios.boot-ready view=connect more'), 'connect');
  assert.equal(parseIosBootReadyView('agent-up.ios.boot-ready view=pending'), 'pending');
  assert.equal(parseIosBootReadyView('unrelated log'), null);
});

test('treats a TurboModule SIGABRT in the shipping binary as a fatal abort', () => {
  const body = 'Exception Type: EXC_CRASH (SIGABRT)\nfacebook::react::ObjCTurboModule::performVoidMethodInvocation';
  assert.equal(classifyIosBootCrash('AgentUp-2026-11-30-1909.crash', body), 'abort');
  assert.equal(classifyIosBootCrash('SpringBoard.crash', body), null);
});

test('fails as soon as the client aborts, even if a boot line already landed', () => {
  const verdict = evaluateIosBootObservation({
    logs: iosBootReadyLine('connect'),
    pidAlive: false,
    crashes: [{
      fileName: 'AgentUp.crash',
      body: 'Exception Type: EXC_CRASH (SIGABRT)\nRCTTurboModule.mm',
    }],
  });
  assert.equal(verdict.ok, false);
  assert.equal(verdict.ok === false && verdict.fatal, true);
});

test('keeps waiting until first paint, then passes only while the process is still alive', () => {
  const waiting = evaluateIosBootObservation({ logs: '', pidAlive: true, crashes: [] });
  const pending = evaluateIosBootObservation({
    logs: iosBootReadyLine('pending'),
    pidAlive: true,
    crashes: [],
  });
  const ready = evaluateIosBootObservation({
    logs: iosBootReadyLine('connect'),
    pidAlive: true,
    crashes: [],
  });
  const died = evaluateIosBootObservation({ logs: '', pidAlive: false, crashes: [] });
  assert.deepEqual(waiting, { ok: false, fatal: false });
  assert.deepEqual(pending, { ok: true, view: 'pending' });
  assert.deepEqual(ready, { ok: true, view: 'connect' });
  assert.equal(died.ok, false);
  assert.equal(died.ok === false && died.fatal, true);
});
