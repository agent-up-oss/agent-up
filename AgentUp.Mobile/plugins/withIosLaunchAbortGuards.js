'use strict';

const fs = require('node:fs');
const path = require('node:path');

const TURBO_MODULE_RELATIVE =
  'node_modules/react-native/ReactCommon/react/nativemodule/core/platform/ios/ReactCommon/RCTTurboModule.mm';
const SCREEN_RELATIVE = 'node_modules/react-native-screens/ios/RNSScreen.mm';
const LOG_RELATIVE = 'node_modules/react-native/React/Base/RCTLog.mm';
const BOOT_CONSOLE_MARKER = 'AgentUp boot probe console mirror';
const DEFAULT_LOG_STATEMENT = 'os_log_with_type(RCTLogForLogSource(source), RCTLogTypeForLogLevel(level), "%{public}s", message.UTF8String);';

function patchBootConsoleLog(contents) {
  if (contents.includes(BOOT_CONSOLE_MARKER)) {
    return { contents, changed: false };
  }
  if (!contents.includes(DEFAULT_LOG_STATEMENT)) {
    throw new Error('iOS boot console probe: RCTLog.mm default log function is missing');
  }
  return {
    changed: true,
    contents: '#include <stdio.h>\n' + contents.replace(DEFAULT_LOG_STATEMENT, `${DEFAULT_LOG_STATEMENT}
      // ${BOOT_CONSOLE_MARKER}: unified logs are not always readable in CI.
      if ([message hasPrefix:@"agent-up.ios.boot-ready view="]) {
        fprintf(stderr, "%s\\n", message.UTF8String);
        fflush(stderr);
      }`),
  };
}

const VOID_THROW_PATTERN =
  /\/\/ Void methods are always async, re-throw instead of converting to\s+\/\/ JSError, same as the async branch in performMethodInvocation\.\s+@throw addModuleIdentityToException\(exception, std::string\{moduleName\}, methodNameStr\);/;
const VOID_THROW_REPLACEMENT = `// Void methods are always async. Rethrowing here is SIGABRT on iOS 26+
    // because nothing can catch an ObjC exception across C++ dispatch frames.
    RCTLogError(
        @"Exception thrown while invoking async method %s.%s: %@",
        moduleName,
        methodNameStr.c_str(),
        exception);`;
const VOID_PATCHED_MARKER = 'Exception thrown while invoking async method %s.%s:';

const SNAPSHOT_PATTERN =
  /UIView \*snapshot = \[self\.view snapshotViewAfterScreenUpdates:self\.screenView\.snapshotAfterUpdates\];\s+snapshot\.frame = self\.view\.bounds;\s+\/\/ fill the whole screen view with the snapshot\s+snapshot\.autoresizingMask = UIViewAutoresizingFlexibleWidth \| UIViewAutoresizingFlexibleHeight;\s+\[self\.view addSubview:snapshot\];/;
const SNAPSHOT_REPLACEMENT = `@try {
    UIView *snapshot = [self.view snapshotViewAfterScreenUpdates:self.screenView.snapshotAfterUpdates];
    if (snapshot == nil) {
      return;
    }
    snapshot.frame = self.view.bounds;
    // fill the whole screen view with the snapshot
    snapshot.autoresizingMask = UIViewAutoresizingFlexibleWidth | UIViewAutoresizingFlexibleHeight;
    [self.view addSubview:snapshot];
  } @catch (NSException *exception) {
    RCTLogError(@"[RNScreens] addSnapshotToView skipped: %@", exception);
  }`;
const SNAPSHOT_PATCHED_MARKER = 'addSnapshotToView skipped';

const WINDOW_GUARD_PATTERN =
  /\/\/ if we dismissed the view natively, it will already be detached from view hierarchy\s+if \(self\.view\.window == nil\) \{\s+return;\s+\}/;
const WINDOW_GUARD_REPLACEMENT = `// if we dismissed the view natively, it will already be detached from view hierarchy
  if (self.view.window == nil) {
    return;
  }

  if (CGRectIsEmpty(self.view.bounds) || self.view.bounds.size.width < 1 || self.view.bounds.size.height < 1) {
    return;
  }`;
const BOUNDS_GUARD_MARKER = 'CGRectIsEmpty(self.view.bounds)';
const PREBUILT_RNCORE_OFF = "ENV['RCT_USE_PREBUILT_RNCORE'] = '0'";
const RN_DEP_OFF = "ENV['RCT_USE_RN_DEP'] = '0'";

function patchVoidTurboModule(contents) {
  if (contents.includes(VOID_PATCHED_MARKER)) {
    return { contents, changed: false };
  }
  if (!VOID_THROW_PATTERN.test(contents)) {
    throw new Error(
      'iOS launch abort guard: RCTTurboModule.mm performVoidMethodInvocation @throw marker is missing',
    );
  }
  let next = contents.replace(VOID_THROW_PATTERN, VOID_THROW_REPLACEMENT);
  if (next.includes('#import "RCTTurboModule.h"') && !next.includes('#import <React/RCTLog.h>')) {
    next = next.replace('#import "RCTTurboModule.h"', '#import "RCTTurboModule.h"\n#import <React/RCTLog.h>');
  }
  return { contents: next, changed: true };
}

function patchScreenSnapshot(contents) {
  let next = contents;
  let changed = false;

  if (!next.includes(BOUNDS_GUARD_MARKER)) {
    if (!WINDOW_GUARD_PATTERN.test(next)) {
      throw new Error('iOS launch abort guard: RNSScreen.mm addSnapshotToView window guard is missing');
    }
    next = next.replace(WINDOW_GUARD_PATTERN, WINDOW_GUARD_REPLACEMENT);
    changed = true;
  }

  if (!next.includes(SNAPSHOT_PATCHED_MARKER)) {
    if (!SNAPSHOT_PATTERN.test(next)) {
      throw new Error('iOS launch abort guard: RNSScreen.mm snapshotViewAfterScreenUpdates call is missing');
    }
    next = next.replace(SNAPSHOT_PATTERN, SNAPSHOT_REPLACEMENT);
    changed = true;
  }

  return { contents: next, changed };
}

function patchFile(projectRoot, relativePath, patcher) {
  const absolute = path.join(projectRoot, relativePath);
  if (!fs.existsSync(absolute)) {
    throw new Error(`iOS launch abort guard: ${relativePath} is missing`);
  }
  const original = fs.readFileSync(absolute, 'utf8');
  const { contents, changed } = patcher(original);
  if (changed) {
    fs.writeFileSync(absolute, contents);
  }
  return { path: absolute, changed };
}

function patchPodfileCompileFromSource(contents) {
  if (contents.includes(PREBUILT_RNCORE_OFF) && contents.includes(RN_DEP_OFF)) {
    return { contents, changed: false };
  }
  let next = contents;
  if (!next.includes(RN_DEP_OFF)) {
    next = `${RN_DEP_OFF}\n${next}`;
  }
  if (!next.includes(PREBUILT_RNCORE_OFF)) {
    next = `${PREBUILT_RNCORE_OFF}\n${next}`;
  }
  return { contents: next, changed: true };
}

function applyIosLaunchAbortGuards(projectRoot, iosProjectRoot) {
  const result = {
    turboModule: patchFile(projectRoot, TURBO_MODULE_RELATIVE, patchVoidTurboModule),
    screen: patchFile(projectRoot, SCREEN_RELATIVE, patchScreenSnapshot),
    bootConsole: patchFile(projectRoot, LOG_RELATIVE, patchBootConsoleLog),
  };
  if (iosProjectRoot) {
    result.podfile = patchFile(iosProjectRoot, 'Podfile', patchPodfileCompileFromSource);
  }
  return result;
}

function withIosLaunchAbortGuards(config) {
  const { withDangerousMod, withPodfileProperties } = require('expo/config-plugins');
  const withSourceBuild = withPodfileProperties(config, podfileConfig => {
    podfileConfig.modResults['ios.buildReactNativeFromSource'] = 'true';
    return podfileConfig;
  });
  return withDangerousMod(withSourceBuild, [
    'ios',
    async iosConfig => {
      applyIosLaunchAbortGuards(
        iosConfig.modRequest.projectRoot,
        iosConfig.modRequest.platformProjectRoot,
      );
      return iosConfig;
    },
  ]);
}

module.exports = withIosLaunchAbortGuards;
module.exports.TURBO_MODULE_RELATIVE = TURBO_MODULE_RELATIVE;
module.exports.SCREEN_RELATIVE = SCREEN_RELATIVE;
module.exports.LOG_RELATIVE = LOG_RELATIVE;
module.exports.BOOT_CONSOLE_MARKER = BOOT_CONSOLE_MARKER;
module.exports.patchBootConsoleLog = patchBootConsoleLog;
module.exports.VOID_PATCHED_MARKER = VOID_PATCHED_MARKER;
module.exports.PREBUILT_RNCORE_OFF = PREBUILT_RNCORE_OFF;
module.exports.RN_DEP_OFF = RN_DEP_OFF;
module.exports.patchVoidTurboModule = patchVoidTurboModule;
module.exports.patchScreenSnapshot = patchScreenSnapshot;
module.exports.patchPodfileCompileFromSource = patchPodfileCompileFromSource;
module.exports.applyIosLaunchAbortGuards = applyIosLaunchAbortGuards;
