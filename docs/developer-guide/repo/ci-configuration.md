---
title: CI Configuration
---

# CI Configuration

<DocWhat>
This page lists the repository secrets and variables the Agent-Up CI workflow reads. Signing and release steps stay optional when their credentials are absent.
</DocWhat>

<DocFacts>
<DocFact label="Secrets">Settings → Secrets and variables → Actions → Secrets</DocFact>
<DocFact label="Variables">The Variables tab in the same location</DocFact>
<DocFact label="Coverage">Uploads skip when CODECOV_TOKEN is empty</DocFact>
</DocFacts>

<DocSpine>
<DocBeat>Coverage uploads the Cobertura reports the local gate already produced</DocBeat>
<DocBeat>Signing stays optional until the matching secrets and variables are set</DocBeat>
<DocBeat>Release publishes a stable cut on a push to main. Other branches run as pull requests</DocBeat>
</DocSpine>

<DocContract label="Location">Settings → Secrets and variables → Actions</DocContract>

The Agent-Up CI workflow runs on every pull request and every push to `main`. Signing and release steps degrade gracefully when their credentials are absent. Codecov uploads also skip when `CODECOV_TOKEN` is unavailable, which is how GitHub withholds repository secrets from Dependabot and fork pull requests. Patch coverage and the slice floor still run in Source · .NET suites and coverage.

## Code coverage

| Secret | Value |
|---|---|
| `CODECOV_TOKEN` | Repository upload token from Codecov. Passed to the `source-coverage` action as `codecov-token`, and mapped onto Desktop as `env.CODECOV_TOKEN`, because GitHub Actions cannot read `secrets` in `if` conditions. Uploads skip when that value is empty, which is how GitHub withholds the secret from Dependabot and fork runs. |

Source · .NET suites and coverage uploads each test project's Cobertura output separately. Each
upload has a test-project-specific Codecov flag, such as
`agentup-server-tests`, so Codecov can filter the production-project coverage
contributed by an individual test module. Desktop · Native Linux uploads `AgentUp.Tests`
regular and headless E2E coverage under the `agentup-tests` flag.

## Signing — macOS

Requires an [Apple Developer Program](https://developer.apple.com/programs/) membership ($99/year).

You need two separate certificates from the Apple Developer portal: a **Developer ID Application** certificate (signs the individual Mach-O binaries inside the package) and a **Developer ID Installer** certificate (signs the `.pkg` itself). Export each as a `.p12` file with a password, then base64-encode it: `base64 -i cert.p12 | pbcopy`.

Notarization uses an app-specific password, not your Apple ID login password. Create one at [appleid.apple.com](https://appleid.apple.com) under **Sign-In and Security → App-Specific Passwords**.

| Secret | Value |
|---|---|
| `MACOS_APP_CERTIFICATE` | Base64-encoded Developer ID Application `.p12` |
| `MACOS_APP_CERTIFICATE_PASSWORD` | Password for the Developer ID Application `.p12` |
| `MACOS_INSTALLER_CERTIFICATE` | Base64-encoded Developer ID Installer `.p12` |
| `MACOS_INSTALLER_CERTIFICATE_PASSWORD` | Password for the Developer ID Installer `.p12` |
| `MACOS_NOTARIZE_APPLE_ID` | Apple ID email associated with the developer account |
| `MACOS_NOTARIZE_APP_SPECIFIC_PASSWORD` | App-specific password from appleid.apple.com |
| `MACOS_NOTARIZE_TEAM_ID` | Team ID from the Apple Developer portal (top-right of the Certificates page) |
| `KEYCHAIN_PASSWORD` | Any random string — used to protect the temporary keychain created on the runner |

Enable macOS signing by setting the repository variable `MACOS_SIGNING_ENABLED` to `true`.

## Signing — Windows

Requires an [Azure Trusted Signing](https://learn.microsoft.com/en-us/azure/trusted-signing/) account. This is Microsoft's HSM-backed cloud signing service — no hardware token required. Identity validation (same process as a traditional OV code-signing certificate) takes 1–5 business days.

Setup steps:
1. Create an Azure subscription and a Trusted Signing account resource (`Microsoft.CodeSigning/codeSigningAccounts`).
2. Complete identity validation in the Azure portal.
3. Create a **Certificate Profile** (choose Public Trust).
4. Create a **Service Principal** (App Registration) and assign it the `Trusted Signing Certificate Profile Signer` role on the account.
5. Generate a client secret for the service principal.

| Secret | Value |
|---|---|
| `AZURE_TENANT_ID` | Azure AD directory (tenant) ID |
| `AZURE_CLIENT_ID` | Service principal application (client) ID |
| `AZURE_CLIENT_SECRET` | Service principal client secret |
| `AZURE_TRUSTED_SIGNING_ENDPOINT` | Account endpoint URL, e.g. `https://eus.codesigning.azure.net/` |
| `AZURE_TRUSTED_SIGNING_ACCOUNT` | Trusted Signing account resource name |
| `AZURE_TRUSTED_SIGNING_CERT_PROFILE` | Certificate profile name |

Enable Windows signing by setting the repository variable `AZURE_SIGNING_ENABLED` to `true`.

## Signing — Linux

Linux packages are GPG-signed. No external account is required — generate a dedicated key pair locally.

```bash
gpg --full-gen-key          # RSA 4096, set a long expiry or none
gpg --list-secret-keys --keyid-format LONG   # note the key ID
gpg --export-secret-keys --armor <KEY_ID>    # copy the output into the secret
gpg --export --armor <KEY_ID> > packaging/linux/agent-up-signing.asc  # commit the public key
```

| Secret | Value |
|---|---|
| `GPG_SIGNING_PRIVATE_KEY` | Armored private key (`--export-secret-keys --armor`) |
| `GPG_SIGNING_PASSPHRASE` | GPG key passphrase |

Enable Linux signing by setting the repository variable `LINUX_SIGNING_ENABLED` to `true`.

The signing step produces a detached `agent-up-ubuntu-linux-x64.deb.asc` signature file alongside the `.deb`. Users can verify with:

```bash
gpg --import agent-up-signing.asc
gpg --verify agent-up-ubuntu-linux-x64.deb.asc agent-up-ubuntu-linux-x64.deb
```

## Release

The release job uses `GITHUB_TOKEN`, which GitHub provides automatically. No setup required.

On `main`, Release runs when semantic-release determines a new version is warranted based on [Conventional Commits](https://www.conventionalcommits.org/). Other branches are pull requests and do not publish.

The same release publishes the Server image and `agent-up-helm` chart to Docker Hub. Create the public repositories `themassiveone/agent-up-server` and `themassiveone/agent-up-helm` on Docker Hub, then add a token with write access.

| Secret | Value |
|---|---|
| `DOCKERHUB_USERNAME` | Docker Hub username or organization account used to push |
| `DOCKERHUB_TOKEN` | Docker Hub access token with write access to those repositories |

If those secrets are missing, the GitHub release still succeeds until semantic-release reaches the container and chart publish steps, which then fail.

LocalInstaller NuGet publishing is optional. Add `NUGET_API_KEY` to publish `LocalInstaller.Core`, `LocalInstaller.App`, `LocalInstaller.Packaging`, and `LocalInstaller.Smoke` packages from the `localinstaller.yml` release job; when the secret is absent, the GitHub release still publishes the NuGet package files and separately labeled sample installer assets.

## Mobile store release

The Mobile · Android store bundle and Mobile · iOS store archive legs of `ci.yml`
build and sign the native binaries on every run, and upload the signed AAB and IPA
to GitHub Actions artifacts with 1-day retention. Store upload and `android-v*` /
`ios-v*` GitHub releases run only in Mobile release, on a `workflow_dispatch`
that names a mobile channel. The desktop signing and release steps skip when
credentials are absent. The store legs record a declared skip for Dependabot and
for pull requests from forks, because GitHub withholds Actions secrets from both;
any other run without the signing secrets fails. Play upload secrets are required
only by Mobile release.
The same Apple Match secret names as other MassiveCreationLab iOS apps can be
copied onto this repository. Full flow: [Mobile store release](./mobile-store-release.md).

| Secret | Value |
|---|---|
| `MATCH_REPOSITORY` | Match git store as `org/repo`, typically `MassiveCreationLab/certificates` |
| `MATCH_PASSWORD` | OpenSSL passphrase for encrypted Match files |
| `MATCH_DEPLOY_KEY` | SSH deploy key for the certificates repository |
| `APPSTORE_KEY_ID` | App Store Connect API key id |
| `APPSTORE_ISSUER_ID` | App Store Connect API issuer id |
| `APPSTORE_P8` | App Store Connect API private key contents |
| `GH_PAT` | GitHub token used only by Mobile iOS certificates `init_ci` |
| `ANDROID_KEYSTORE_BASE64` | Base64-encoded Play upload keystore |
| `ANDROID_KEYSTORE_PASS` | Upload keystore password |
| `ANDROID_KEYALIAS_NAME` | Upload key alias |
| `ANDROID_KEYALIAS_PASS` | Upload key password |
| `GOOGLE_PLAY_SERVICE_ACCOUNT_JSON` | Play Developer API service-account JSON |
| `SENTRY_DSN_MOBILE_IOS` | Optional `agent-up-mobile-ios` DSN inlined into the iOS store JS bundle |
| `SENTRY_DSN_MOBILE_ANDROID` | Optional `agent-up-mobile-android` DSN inlined into the Android store JS bundle |

## Sentry product telemetry

The GitOps `sentry-configurator` Job creates `agent-up-server`,
`agent-up-desktop`, `agent-up-cli`, and `agent-up-mobile` on the self-hosted
Sentry and writes their DSNs to Secret `agent-up-sentry-dsn`. Copy the
packaged Server and CLI keys into GitHub Actions secrets. Cluster Helm
Server does **not** use a GitHub secret: it reads `SENTRY_DSN` from that
generated Secret.

Packaged Desktop and Mobile store/web builds send to sentry.io org
`agent-up-oss`. Mobile production web builds read Cloudflare Pages
`SENTRY_DSN_MOBILE_WEB` (`SENTRY_DSN_MOBILE` remains a fallback). If
`EXPO_PUBLIC_SENTRY_DSN` is already set in that environment, it wins.
A leftover self-hosted `SENTRY_DSN_MOBILE` still sends there, not to
sentry.io. Native store builds read GitHub `SENTRY_DSN_MOBILE_IOS` or
`SENTRY_DSN_MOBILE_ANDROID`. A set DSN is always on.

GitHub `SENTRY_AUTH_TOKEN` is the organization token the iOS and Android
store jobs pass to `sentry-cli` for source maps and debug files. Cloudflare
Pages needs the same name in its own environment for the web export; GitHub
does not inject it there. Unset token leaves the binaries as ingest-only.

CI passes `SENTRY_DSN_DESKTOP` and `SENTRY_DSN_CLI` into .NET publish, and
`SENTRY_DSN_SERVER` into native packaging. Unset secrets leave those
binaries as SDK no-ops.

| Secret | Value |
|---|---|
| `SENTRY_DSN_SERVER` | `agent-up-server` DSN for packaged Server service env at package time |
| `SENTRY_DSN_DESKTOP` | sentry.io `agent-up-desktop` DSN for native Desktop publish (`/p:SentryDsn=...`) |
| `SENTRY_DSN_CLI` | self-hosted `agent-up-cli` DSN for native CLI publish (`/p:SentryDsn=...`) |
| `SENTRY_DSN_MOBILE_IOS` | sentry.io `agent-up-mobile-ios` DSN for the iOS store job |
| `SENTRY_DSN_MOBILE_ANDROID` | sentry.io `agent-up-mobile-android` DSN for the Android store job |
| `SENTRY_AUTH_TOKEN` | Organization token for `sentry-cli` source-map and debug-file upload on the Mobile store jobs. Also set this name on Cloudflare Pages for web maps. Never baked into the app. |

Do not put a DSN in Helm values or in Docker images. Unset DSN means the SDK
is a no-op. Inbound filters and rate limits on the public Desktop, CLI, and
Mobile projects mitigate DSN spam.

Event tags, error-only SDK policy, and injection paths are documented in
[Product telemetry](./telemetry.md).

## JetBrains Marketplace

JetBrains Marketplace publishing is optional. Create the Agent-Up plugin entry in JetBrains Marketplace once, then add a Marketplace token from the vendor profile. On `main`, the release job publishes `Plugins/Jetbrains` through Gradle after the GitHub release succeeds, using the same planned release version that was injected into the release ZIP.

| Secret | Value |
|---|---|
| `JETBRAINS_MARKETPLACE_TOKEN` | JetBrains Marketplace publishing token |
| `JETBRAINS_PLUGIN_CERTIFICATE_CHAIN` | Optional Base64-encoded plugin signing certificate chain |
| `JETBRAINS_PLUGIN_PRIVATE_KEY` | Optional Base64-encoded plugin signing private key |
| `JETBRAINS_PLUGIN_PRIVATE_KEY_PASSWORD` | Optional private-key password |

If `JETBRAINS_MARKETPLACE_TOKEN` is not configured, a `main` release still builds the plugin ZIP and attaches it to the GitHub release, but skips Marketplace publishing.

## Repository Variables

Variables control which signing steps run. They are not secrets and can be read freely in workflow `if:` conditions.

| Variable | Effect when set to `true` |
|---|---|
| `MACOS_SIGNING_ENABLED` | Enables real macOS signing (requires the macOS secrets above) |
| `AZURE_SIGNING_ENABLED` | Enables real Windows signing via Azure Trusted Signing (requires the Azure secrets above) |
| `LINUX_SIGNING_ENABLED` | Enables real Linux GPG signing (requires the GPG secrets above) |
| `SIGNING_SMOKE_TEST` | Runs a credential-free signing dry run on all platforms: ad-hoc `codesign` on macOS, self-signed certificate via `signtool` on Windows, throwaway GPG key on Linux. Useful for validating the signing pipeline before real credentials are available. |

`SIGNING_SMOKE_TEST` and the platform-specific `*_SIGNING_ENABLED` variables are mutually exclusive in intent. Setting both at the same time would sign files twice.

<DocNext href="/developer-guide/repo/telemetry" title="Product telemetry">
How CI injects optional Sentry DSNs into packaged binaries.
</DocNext>
