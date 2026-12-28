---
bug_id: BUG-005
status: fixed
severity: high
scope: api
title: debug-sessions endpoint is anonymously reachable and echoes the auth token
---

# BUG-005 — debug-sessions anonymously reachable, echoes auth token

## Report

Discovered during the backend comparison against Jellyfin-Enhanced (owner
approved the fixes, 2026-12-28). The debug endpoint was added to inspect
claims while diagnosing widget visibility; it ships without authentication.

## Location

`Jellyfin.Plugin.ActiveStreams/Controllers/ActiveStreamsController.cs:56-79`
— `[HttpGet("debug-sessions")]` :59 with **no** `[Authorize]`; claims echo
:63 dumps every claim type/value; doc comment :57 says "(no auth)".

## RCA

Jellyfin 12 configures only `options.DefaultPolicy`
(`Jellyfin.Server/Extensions/ApiServiceCollectionExtensions.cs`) and sets
**no `FallbackPolicy`** — DefaultPolicy applies only when `[Authorize]` is
present, so endpoints without the attribute are anonymously reachable (same
posture as the core playlist disclosure GHSA-9x85). Consequences:

1. **Unauthenticated session enumeration.** Anyone who can reach the server
   gets all sessions: user ids, usernames, clients, device names,
   now-playing item names.
2. **Auth token echo.** When called *with* authentication, :63 echoes every
   claim — including `Jellyfin-Token` (the raw auth token,
   `InternalClaimTypes.Token`) — into the response body, where it can land in
   browser history, proxies, or logs.

Jellyfin-Enhanced has no equivalent endpoint.

## Fix approach

Keep the debugging utility, remove the exposure:

1. `[Authorize(Policy = "RequiresElevation")]` — admin-only, the same policy
   the broadcast endpoint already uses (:164).
2. Exclude `Jellyfin-Token` from the claims echo (:63).
3. Correct the doc comment (:57).

(Alternative considered: delete the endpoint. Gating preserves its
diagnostic value for admins; removal remains a one-line option.)

## Verify steps

No C# test harness (precedent: BUG-004).

1. Preflight: `dotnet build -c Release` — green.
2. Grep: attribute present; token claim filtered from the echo.
3. Manual: unauthenticated `GET /ActiveStreams/debug-sessions` → 401;
   admin token → 200 with sessions + claims **without** `Jellyfin-Token`;
   non-admin → 403.

## Implications

- Security fix; no behavior change for legitimate admin debugging.
- Patch bump implied if released (both version files).
