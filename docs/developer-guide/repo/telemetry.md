---
title: Product telemetry
---

# Product telemetry

<DocWhat>
Product telemetry is Agent-Up reporting its own crashes. Workspace and application diagnostics stay in Server audit.
</DocWhat>

The cluster Sentry chart uses the errors-only profile. SDKs send exceptions,
`ILogger` Error events, and Warning breadcrumbs. Traces, spans, and Sentry
metrics stay off (`TracesSampleRate = 0`). Mobile Session Replay is on when
that client's DSN is present: 10% of sessions and 100% of sessions with an
error, with text and media masked. Desktop is Avalonia and has no Sentry
Session Replay recorder, so that project stays errors-only.

## Projects

Desktop and Mobile crash reports go to the sentry.io org `agent-up-oss`.
A baked-in DSN is always on. There is no Settings toggle. Unset DSN is still
a no-op.

| Project | Process |
|---|---|
| `agent-up-desktop` | Packaged Desktop |
| `agent-up-mobile-ios` | Mobile iOS store archive (CI) |
| `agent-up-mobile-android` | Mobile Android store bundle (CI) |
| `agent-up-mobile-web` | Mobile Cloudflare Pages web export. Events reach sentry.io only when `SENTRY_DSN_MOBILE_WEB` is set; a leftover `SENTRY_DSN_MOBILE` stays on self-hosted |

Server and CLI stay on the GitOps self-hosted Sentry. Those four projects
(`agent-up-server`, `agent-up-desktop`, `agent-up-cli`, `agent-up-mobile`)
are still created by the `sentry-configurator` Job for the cluster. Packaged
Desktop uses the sentry.io DSN from GitHub `SENTRY_DSN_DESKTOP`, not the
cluster secret.

## Identity tags

Every event carries:

- **release**: informational version, image tag, or Mobile app version
- **environment**: `development` or `production`
- **tags**: `agentup.component` (`server` / `desktop` / `cli` / `mobile`),
  `agentup.deployment` (`helm` when `KUBERNETES_SERVICE_HOST` is set, otherwise
  `development` or `packaged`), and `agentup.rid` when known

Unset DSN is a no-op. Do not put a DSN in Helm values or in the Server image.
Do not mint Sentry auth tokens at runtime.

## Injection

| Audience | Source |
|---|---|
| Helm Server | Generated Secret `agent-up-sentry-dsn` key `SENTRY_DSN` (`optional: true`) via `server.existingSentrySecret` |
| Packaged Server | GitHub `SENTRY_DSN_SERVER` copied to service env at package time |
| Desktop / CLI | GitHub `SENTRY_DSN_DESKTOP` / `SENTRY_DSN_CLI` compiled with `/p:SentryDsn=...`; runtime `SENTRY_DSN` wins. Desktop is always on when that DSN is present. CLI is not on sentry.io. |
| Mobile web | Cloudflare Pages `SENTRY_DSN_MOBILE_WEB` forwarded as `EXPO_PUBLIC_SENTRY_DSN` at web export. `EXPO_PUBLIC_SENTRY_DSN` already in the environment wins, then `SENTRY_DSN_MOBILE_WEB`, then legacy `SENTRY_DSN_MOBILE`. A leftover self-hosted `SENTRY_DSN_MOBILE` still sends there, not to sentry.io. Cloudflare `SENTRY_AUTH_TOKEN` uploads web source maps during that export, then the maps are deleted from `dist`. |
| Mobile iOS | GitHub `SENTRY_DSN_MOBILE_IOS` exported as `EXPO_PUBLIC_SENTRY_DSN` on the iOS store job so Metro inlines it while Fastlane bundles the Release binary. `SENTRY_AUTH_TOKEN` uploads source maps and dSYMs for `agent-up-mobile-ios`. |
| Mobile Android | GitHub `SENTRY_DSN_MOBILE_ANDROID` exported as `EXPO_PUBLIC_SENTRY_DSN` on the Android store job. `SENTRY_AUTH_TOKEN` uploads source maps and mappings for `agent-up-mobile-android`. |

The Mobile Expo config appends `@sentry/react-native/expo` with org `agent-up-oss` and EU `https://de.sentry.io/`. `disableAutoUpload` stays true until GitHub `SENTRY_AUTH_TOKEN` is present, then the iOS and Android store jobs upload source maps and native debug files for that store project's DSN. It does not set `useNativeInit`: starting Sentry before Hermes has aborted iOS launches. Metro stays the Expo default plus the singleton resolver; `withSentryConfig` is not applied, because wrapping the Release serializer left the iOS simulator on the Expo splash until **Mobile · Boot the iOS client** timed out. Native maps still upload through the Expo Xcode/Gradle phases; web maps still upload from `expo export --source-maps external`. Unset DSN keeps `Sentry.init` a no-op. The web export only inlines `process.env.EXPO_PUBLIC_SENTRY_DSN` when that name is a static member access; a dynamic `env[name]` lookup leaves the Cloudflare bundle with no DSN. Cloudflare Pages also needs `SENTRY_AUTH_TOKEN` for web source maps; GitHub's token does not reach that build. Session Replay uses that same SDK: `browserReplayIntegration` on web and `mobileReplayIntegration` on iOS and Android. Do not add a second `@sentry/react` package. Do not put `SENTRY_AUTH_TOKEN` in the app bundle.

Local Desktop `.env` may set `SENTRY_DSN`. Local Mobile reads `EXPO_PUBLIC_SENTRY_DSN` only; `SENTRY_DSN` has no effect there. A set variable for that product always reports crashes.

CI secret names are listed in [CI Configuration](./ci-configuration.md).
Cluster project creation lives in the GitOps `sentry-configurator` app.
