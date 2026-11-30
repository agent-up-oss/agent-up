#!/usr/bin/env bash
# What the shipping iOS boot binary is built from.
#
# Same split as mobile-app-key.sh: `dependencies` is the native compile graph, `key` is that plus
# every source that Metro bundles. An exact hit means the previous run's simulator .app is this
# run's .app, so the boot job launches it instead of compiling React Native from source again.
set -euo pipefail

sum() {
  if command -v shasum >/dev/null 2>&1; then shasum -a 256; else sha256sum; fi
}

hash_of() {
  git ls-files -s -- "$@" | sum | cut -c1-16
}

dependencies="$(hash_of AgentUp.Mobile/package-lock.json AgentUp.Mobile/package.json AgentUp.Mobile/app.json AgentUp.Mobile/app.config.js AgentUp.Mobile/plugins AgentUp.Mobile/scripts/mobile-expo-config.js)"
# ios-boot-smoke.mjs is the launch waiter, not Metro input. Hashing it forced a 50-minute
# compile-from-source on every waiter fix while the shipping .app bytes stayed the same.
contents="$(hash_of AgentUp.Mobile ':!AgentUp.Mobile/scripts/ios-boot-smoke.mjs' ':!AgentUp.Mobile/scripts/ios-boot-smoke.test.mjs' AgentUp.Chat AgentUp.AgentAuth AgentUp.ServerClient AgentUp.DesignSystem AgentUp.WebAudit)"

{
  echo "dependencies=$dependencies"
  echo "key=$contents"
} >> "${GITHUB_OUTPUT:-/dev/stdout}"

echo "Dependency set: $dependencies"
echo "App contents:   $contents"
