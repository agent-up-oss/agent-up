#!/usr/bin/env bash
set -euo pipefail

# An epic manager checking a deployed environment outside the Server host:
#   ExternalAccessE2E - a real nginx edge routes three host names to a staged frontend, its API,
#                       and an admin site. The names resolve through /etc/hosts, the same host
#                       resolver a cluster ingress name goes through. A published Server's epic
#                       manager reaches the two names its committed agent-up.json allowlists -
#                       from the headless browser, from the page's own fetches, and from a hosted
#                       desktop application - and is refused the third; every other member kind
#                       is refused all three.
# Chromium comes from Nix, as it does for the Server. Xvfb comes from the runner.

root="$(cd "$(dirname "$0")/../.." && pwd)"
cd "$root"
fixtures="$root/.github/scripts/external-access-e2e"
network="agent-up-external-access-e2e"
hosts=(staging.harbor.test api.staging.harbor.test admin.harbor.test)

sudo_if_needed() {
  if [ "$(id -u)" -eq 0 ]; then "$@"; else sudo "$@"; fi
}

cleanup() {
  docker rm -f agent-up-e2e-edge agent-up-e2e-upstream >/dev/null 2>&1 || true
  docker network rm "$network" >/dev/null 2>&1 || true
  sudo_if_needed sed -i '/# agent-up-external-access-e2e$/d' /etc/hosts || true
}
trap cleanup EXIT
cleanup

if ! command -v Xvfb >/dev/null; then
  sudo_if_needed apt-get update -qq
  sudo_if_needed apt-get install -y -qq xvfb
fi

image="nginx:1.27-alpine"
docker network create "$network" >/dev/null
docker run -d --name agent-up-e2e-upstream --network "$network" --network-alias upstream \
  -v "$fixtures/upstream.conf:/etc/nginx/conf.d/default.conf:ro" \
  -v "$fixtures/site:/srv:ro" "$image" >/dev/null
docker run -d --name agent-up-e2e-edge --network "$network" \
  -v "$fixtures/edge.conf:/etc/nginx/conf.d/default.conf:ro" "$image" >/dev/null

edge="$(docker inspect -f '{{range .NetworkSettings.Networks}}{{.IPAddress}}{{end}}' agent-up-e2e-edge)"
if [ -z "$edge" ]; then
  echo "The nginx edge has no address." >&2
  exit 1
fi
for host in "${hosts[@]}"; do
  echo "$edge $host # agent-up-external-access-e2e" | sudo_if_needed tee -a /etc/hosts >/dev/null
done

# Waits on the edge answering, not on time.
deadline=$((SECONDS + 60))
until curl -fsS --noproxy '*' "http://api.staging.harbor.test/status" | grep -q healthy; do
  if [ "$SECONDS" -ge "$deadline" ]; then
    echo "The nginx edge never answered for api.staging.harbor.test." >&2
    docker logs agent-up-e2e-edge >&2 || true
    exit 1
  fi
  sleep 1
done

results="artifacts/test-results/external-access-e2e"
mkdir -p "$results"

run_tests() {
  dotnet test AgentUp.Server.Tests/AgentUp.Server.Tests.csproj \
    --results-directory "$results" \
    --logger 'trx;LogFileName=ExternalAccessE2E.trx' \
    --blame-hang-timeout 15m \
    --filter 'Category=ExternalAccessE2E'
}

if [ -n "${AGENTUP_EXTERNAL_ACCESS_E2E_CHROMIUM:-}" ]; then
  run_tests
else
  export -f run_tests
  export results
  nix-shell -p chromium --run 'export AGENTUP_EXTERNAL_ACCESS_E2E_CHROMIUM="$(command -v chromium)"; run_tests'
fi
