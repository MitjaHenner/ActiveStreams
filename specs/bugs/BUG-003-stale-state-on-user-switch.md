---
bug_id: BUG-003
status: fixed
severity: low
scope: web
title: Widget keeps stale state on in-SPA user switch
---

# BUG-003 — Widget keeps stale state on in-SPA user switch

## Report

Owner asked to port the user-switch teardown hardening from
Jellyfin-Enhanced (upstream `js/extras/active-streams.js`: `_generation`
counter :829, destroy-increment :1285, `JE.session.onUserChange` → destroy +
`je:user-data-loaded` → initialize :1303-1307). Upstream rationale: the panel
shows other users' sessions and the visibility gate was evaluated for the old
user — "so a non-admin never inherits the admin panel". Owner approved the
standalone-adapted plan shape in conversation (watchdog on the existing 30s
poll tick instead of JE framework events).

## Location

`Jellyfin.Plugin.ActiveStreams/js/active-streams.js` (pre-edit line numbers):

- State block :11-18 — no generation counter, no user-id baseline.
- `loadCurrentUser()` :510 — caches `_currentUser` for the page lifetime;
  never invalidated.
- `updateCounter()` :926 — resumes after `await fetchSessions()` and mutates
  `_lastUpdated`, the header button, and the panel with no torn-down check.
- `tryInjectHeader()` :1556 — 500ms × 30-attempt retry chain; a chain started
  before teardown re-injects button + panel afterwards.
- `startPollFallback()` :999 — 30s safety-net tick; no user-change detection.
- `destroy()` :1643 — thorough cleanup, but no internal caller ever invokes
  it; `initialize()` :1631 runs once per script load (bootstrap :1668).

## RCA

Three gaps, one exposure:

1. **No teardown trigger.** `destroy()` is never called internally; the
   widget initializes once per page load and `_currentUser` is cached for the
   page's lifetime.
2. **Zombie async resumes.** `updateCounter` and the `tryInjectHeader` retry
   chain resume after `await`/`setTimeout` and touch DOM/state without
   checking that teardown happened meanwhile. A resumed retry chain can
   re-inject the button after `destroy()` removed it.
3. **No user-switch detection.** Vanilla jellyfin-web reloads the page on
   user switch (sign-out/sign-in), which resets everything — so the exposure
   is conditional on something switching users inside the SPA:
   Jellyfin-Enhanced's live user-switch feature or a profile-switcher plugin
   running alongside. Then a non-admin can inherit the previous (admin) user's
   panel, and the cached `_currentUser` mis-evaluates visibility.

Severity low: hardening for coexistence scenarios, not a defect in the
vanilla reload flow.

## Fix approach

Mirror upstream's patterns, standalone-adapted (JE framework events
`JE.session.onUserChange` / `je:user-data-loaded` do not exist here):

1. `_generation` counter; `destroy()` increments it (invalidating in-flight
   work) and nulls `_currentUser` (user may have switched; re-resolve on next
   `initialize`).
2. `tryInjectHeader(attempts, generation)` captures the generation; the retry
   recursion passes it through; bails if it changed ("torn down while
   retrying").
3. `updateCounter` captures the generation and bails right after
   `await fetchSessions()` if it changed. Adaptation: upstream guards inside
   `fetchSessions`; here `updateCounter` is the only caller (:933) and the
   state-touching resume point, so the guard sits there (protects
   `_lastUpdated`, header DOM, and `renderPanel`).
4. User-switch watchdog `checkUserSwitch()` on the existing 30s poll tick:
   compares `ApiClient.getCurrentUserId()` against a `_currentUserId`
   baseline (captured at bootstrap); on change it updates the baseline, then
   `destroy()` + `initialize()` — re-evaluating visibility for the new user.
   Upstream's event pairing adapted to polling because standalone has no
   framework events; detection latency ≤ one tick (30s).

Known limitation (documented in code): the watchdog lives inside the poll
timer, which only runs while the widget is visible (started via
`initialize` → `startWebSocket`). A hidden→visible switch (non-admin → admin
with `ShowForAdminsOnly=true`) is not detected until page reload. The
security-relevant direction (visible admin → non-admin) is covered.

## Verify steps

No JS test harness exists in the repo (precedent: BUG-001 / e8b9bc8 and
BUG-002 ran under the Visual-Slices/manual-verification provision).
Verification:

1. `node --check Jellyfin.Plugin.ActiveStreams/js/active-streams.js` —
   syntax green.
2. Grep: `_generation` declared + incremented in `destroy()`; guards present
   in `tryInjectHeader` and `updateCounter`; `checkUserSwitch` defined and
   called from the poll tick; bootstrap baselines `_currentUserId`.
3. Preflight: `dotnet build -c Release` — 0 errors, 0 warnings.
4. Manual regression (rebuild — JS is an embedded resource baked into the
   DLL): reload Jellyfin; widget initializes, counter updates, panel
   opens/closes, real-time WS updates still work — no behavior change when
   no user switch occurs.
5. Manual switch test (meaningful only with JE alongside or a
   profile-switcher plugin): switch users inside the SPA → within ≤30s the
   widget tears down and re-initializes for the new user; a non-admin never
   sees the previous admin's panel. Vanilla sign-out/sign-in reloads the
   page, so state is fresh by construction.

## Implications

- No config/API surface change; pure lifecycle hardening.
- Patch bump implied if released — must touch both
  `Jellyfin.Plugin.ActiveStreams/Jellyfin.Plugin.ActiveStreams.csproj`
  (`<Version>`) and `build.yaml` (`version:`, 4-component). Rides with the
  pending BUG-002 badge change for the next release.

## Follow-up (2026-12-29 review)

- `destroy()` now also resets the `_pluginConfig` cache, so a re-initialize
  after a user switch re-fetches `IsEnabled`/`ShowForAdminsOnly` instead of
  reusing values cached before the switch.