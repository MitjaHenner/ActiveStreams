---
bug_id: BUG-006
status: fixed
severity: medium
scope: api
title: IsEnabled / ShowForAdminsOnly enforced only in the browser
---

# BUG-006 — Config toggles not enforced server-side

## Report

Discovered during the backend comparison against Jellyfin-Enhanced (owner
approved the fixes, 2026-12-28). The plugin's config page exposes IsEnabled
and ShowForAdminsOnly; only the widget JS honours them.

## Location

- Config: `Jellyfin.Plugin.ActiveStreams/Configuration/PluginConfiguration.cs:15-16,22,27`.
- Client-side enforcement: `Jellyfin.Plugin.ActiveStreams/js/active-streams.js:530-539`
  (`isVisible`: IsEnabled gate, admin check, `!ShowForAdminsOnly` fallback).
- Server gap: `ActiveStreamsController.cs` `GetSessions` :88-89 and
  `Broadcast` :164-165 never read the config (only `GetScript` reads
  DevMode).

## RCA

`ShowForAdminsOnly=true` (default) promises admin-only visibility, but
`GET /ActiveStreams/sessions` carries a bare `[Authorize]`: **any**
authenticated user (e.g. a child account) can call it directly and receive
the full session list (usernames, devices, now-playing) — see BUG-004 for
the related over-sharing. `IsEnabled=false` hides the widget but leaves both
APIs callable. The server treats the toggles as decoration; the reference
implementation enforces them server-side (Jellyfin-Enhanced
`JellyfinEnhancedController.cs:12626` → 503 when disabled;
`CanReadActiveSessions` :12645-12652 → 403 unless admin / ActiveStreamsAllUsers
/ TrustedUsers; broadcast gated at :12730).

## Fix approach

Mirror the reference pattern, adapted to this plugin's two toggles:

1. `GetSessions`: `config == null || !config.IsEnabled` → 503;
   `config.ShowForAdminsOnly && !isAdmin` → `Forbid()` (403).
   With `ShowForAdminsOnly=false`, non-admins pass and receive their own
   sessions only (the per-user filter, fixed by BUG-004).
2. `Broadcast`: same IsEnabled → 503 check (JE gates both endpoints);
   admin-only stays via `RequiresElevation`.
3. Script injection unchanged — the widget self-hides client-side when
   disabled; the server gate is the security boundary.

## Verify steps

No C# test harness (precedent: BUG-004).

1. Preflight: `dotnet build -c Release` — green.
2. Manual matrix (rebuild):
   - IsEnabled=false → sessions + broadcast → 503.
   - ShowForAdminsOnly=true: admin → 200 (all sessions); non-admin → 403.
   - ShowForAdminsOnly=false: non-admin → 200 (own sessions only).
   - broadcast as non-admin → 403 (policy); as admin with feature on → 200.

## Implications

- Behavior change for direct API callers only; widget UX unchanged.
- Foundation for the deferred trusted-users allow-list (owner deferred it
  in conversation, 2026-12-28).
- Patch bump implied if released (both version files).

## Follow-up (2026-12-29 review)

- Fix approach item 2 was not implemented by 8d2a8be (GetSessions only).
  Completed: `Broadcast` now returns 503 when `IsEnabled=false`, mirroring
  `GetSessions`; admin-only stays via `RequiresElevation`. The verify matrix
  entry "IsEnabled=false → sessions + broadcast → 503" is now satisfiable.
- Hardening: `GetSessions` no longer falls back to "all sessions" when the
  caller's user id is unresolvable. Jellyfin 12 always issues
  `Jellyfin-UserId` (`CustomAuthenticationHandler`); API-key callers get the
  `Administrator` role and are covered by `isAdmin`. A non-admin without a
  resolvable id now receives an empty list (fail closed) instead of every
  session.
