---
bug_id: BUG-004
status: fixed
severity: high
scope: api
title: Backend cannot identify caller on Jellyfin 12 (user id claim + admin role)
---

# BUG-004 — Backend cannot identify caller on Jellyfin 12

## Report

Discovered during a backend comparison against Jellyfin-Enhanced (owner
approved the fixes in conversation, 2026-12-28). The sessions endpoint's
identity logic assumes Jellyfin 10.x conventions; Jellyfin 12 issues a
different claim set, so neither the admin check nor the user-id resolution
ever succeeds.

## Location

- `Jellyfin.Plugin.ActiveStreams/Controllers/UserHelper.cs:23-27` — claim
  chain `"id"` → `ClaimTypes.NameIdentifier` → `ClaimTypes.Name` →
  `"nameidentifier"`, then `Guid.TryParse`.
- `Jellyfin.Plugin.ActiveStreams/Controllers/ActiveStreamsController.cs:92-93`
  — `User.IsInRole("Administrators")` (plural).
- Affected consumers: `GetSessions` filter :101, `RemoteEndPoint` :108,
  `Broadcast` controlling-session lookup :180.

## RCA

Jellyfin 12's `CustomAuthenticationHandler`
(`Jellyfin.Api/Auth/CustomAuthenticationHandler.cs`, jellyfin master) issues
exactly: `ClaimTypes.Name` = **username**, `ClaimTypes.Role` =
`"Administrator"`/`"User"` (singular, `UserRoles.Administrator`),
`"Jellyfin-UserId"` = user GUID in "N" format
(`InternalClaimTypes.UserId`), plus `Jellyfin-DeviceId/Device/Client/Version/
Token/IsApiKey`. There is **no** `ClaimTypes.NameIdentifier` and **no** `"id"`
claim (NameIdentifier was the 10.x claim).

Two defects, one root cause — the code targets 10.x conventions:

1. **User id unresolvable.** `"id"`/`NameIdentifier`/`"nameidentifier"` are
   never issued; `ClaimTypes.Name` holds the username, so `Guid.TryParse`
   fails → `GetCurrentUserId` returns **null for every real user**.
2. **Admin check never matches.** `IsInRole("Administrators")` (plural) vs
   the issued `"Administrator"` (singular) → `isAdmin` is always false.

Interaction: the defects mask each other. With a null user id, the filter's
`currentUserIdStr == null` branch (:101) passes **all sessions to any
authenticated caller**, so admins still see everything and the dead `isAdmin`
branch goes unnoticed. Visible symptom: `RemoteEndPoint` (:108) is nulled for
everyone — client IPs never show, while the reference
(Jellyfin-Enhanced `JellyfinEnhancedController.cs:12655+`,
`BuildActiveSessionList`) shows IPs to admins. The per-user filter is dead
code; any authenticated user (not just admins) can read the full session list.

Reference: Jellyfin-Enhanced `Helpers/UserHelper.cs` reads `"Jellyfin-UserId"`
with case-insensitive claim matching; `IsAdminUser` uses
`IsInRole("Administrator")` (`JellyfinEnhancedController.cs:6245-6256`).

## Fix approach

1. `UserHelper.GetCurrentUserId`: read `"Jellyfin-UserId"` first with
   case-insensitive matching (JE pattern:
   `claim.Type.Equals(name, StringComparison.OrdinalIgnoreCase)`); keep the
   legacy fallbacks for 10.x.
2. `ActiveStreamsController.cs:93`: `"Administrators"` → `"Administrator"`.
3. Update the stale comment at :96-98 (the "token auth may carry no claims"
   branch remains as a defensive fallback). The `Broadcast`
   controlling-session lookup (:180) starts resolving the admin's real
   session for free (was silently empty).

Fixing both together restores intended behaviour: admins → all sessions +
IPs; non-admins → own sessions only.

## Verify steps

No C# test harness exists in the repo (single csproj; precedent: BUG-001 /
e8b9bc8, BUG-002, BUG-003 ran under the manual-verification provision).

1. Preflight: `dotnet build -c Release` — 0 errors, 0 warnings.
2. Grep: `UserHelper.cs` reads `"Jellyfin-UserId"` first; controller uses
   singular `"Administrator"`.
3. Manual (rebuild; JS/C# baked into the DLL): call
   `GET /ActiveStreams/sessions` as admin → all sessions, `RemoteEndPoint`
   populated; as non-admin → only own sessions, `RemoteEndPoint` null.
   `debug-sessions` claims echo shows `Jellyfin-UserId` present.

## Implications

- No config/API surface change. Fixes the silent over-sharing (all sessions
  to every authenticated user) and restores admin IP visibility.
- Patch bump implied if released — must touch both
  `Jellyfin.Plugin.ActiveStreams/Jellyfin.Plugin.ActiveStreams.csproj`
  (`<Version>`) and `build.yaml` (`version:`, 4-component).

## Follow-up (2026-12-29 review)

- Removed the dead `ClaimTypes.Name` fallback from the claim chain: Jellyfin
  12 issues `Name` as the username, so `Guid.TryParse` never succeeds on it
  (and a GUID-looking username would resolve to an unrelated user id).
  Legacy id fallbacks (`"id"`, `NameIdentifier`, `"nameidentifier"`) kept for
  10.x.
