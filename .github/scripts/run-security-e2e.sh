#!/usr/bin/env bash
set -euo pipefail

# Security tools against a live vulnerable web application on a real loopback listener:
# nmap names the open port, whatweb matches the Apache banner, gobuster finds the hidden
# admin path, sqlmap injects the query parameter, and hydra breaks the weak login. The
# tools run through the same bubblewrap sandbox the Server uses, so the leg proves target
# validation, wordlist materialization, argument building, and confinement together.
# This is the slow ciOnly security-e2e check; the fast Server suite and the test-kind
# watchdog exclude Category=SecurityToolsE2E. Kali tools, bubblewrap, and SecLists come
# from shell.nix, the same shell the Server runs in.

root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root"

results="artifacts/test-results/security-e2e"
mkdir -p "$results"

# Ubuntu 24.04 runners refuse unprivileged user namespaces to binaries without an AppArmor
# profile, and Nix's bwrap has none. Lift that restriction for the run when it is present.
if [ -e /proc/sys/kernel/apparmor_restrict_unprivileged_userns ] && command -v sudo >/dev/null; then
  sudo sysctl -w kernel.apparmor_restrict_unprivileged_userns=0
fi

nix-shell "$root/shell.nix" --run "dotnet test AgentUp.Server.Tests/AgentUp.Server.Tests.csproj \
  --results-directory $results \
  --logger 'trx;LogFileName=security-e2e.trx' \
  --logger 'console;verbosity=detailed' \
  --filter 'Category=SecurityToolsE2E' \
  --blame-crash \
  --blame-hang \
  --blame-hang-timeout 10m"
