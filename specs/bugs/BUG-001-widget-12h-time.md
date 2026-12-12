---
bug_id: BUG-001
status: fixed
severity: low
scope: web
title: Widget footer shows 12-hour AM/PM time despite 24-hour system setting
---

# BUG-001 — Widget footer shows AM/PM on 24-hour systems

## Report

User (project owner) reports: the active-streams widget's "Updated …" footer
corner shows 12-hour AM/PM time even though the system is set to 24-hour time.

## Location

`Jellyfin.Plugin.ActiveStreams/js/active-streams.js:914` (renderPanel footer):

```js
footer.textContent = `Updated ${_lastUpdated.toLocaleTimeString()}`;
```

## RCA (diagnose-root, 4 phases)

### 1. Reproduce

Code inspection + node demonstration (2026-12-12):

- `new Date(2026,11,12,13,5,0).toLocaleTimeString('en-US')` → `1:05:00 PM`
- `new Date(2026,11,12,13,5,0).toLocaleTimeString('en-US',{hour12:false})` → `13:05:00`

### 2. Isolate

Grep across the plugin (`*.js`, `*.html`, `*.cs`) finds exactly one
locale-time-format call site: `active-streams.js:914`. No other
`toLocaleTimeString` / `Intl` usage exists.

### 3. Hypothesize

`toLocaleTimeString()` with no options uses the **browser locale's default**
time format. Browsers derive the hour cycle from the locale (en-US → 12-hour
AM/PM), **not** from the OS 24-hour clock setting. The Jellyfin web client
runs with an en-US locale, so the footer renders AM/PM regardless of the
user's system preference.

### 4. Verify

Node demonstration above confirms the output is locale-dependent and that
`{hour12:false}` deterministically yields 24-hour (`13:05:00`) under any
locale. Root cause confirmed.

## Fix approach

Force 24-hour explicitly at the single call site:

```js
footer.textContent = `Updated ${_lastUpdated.toLocaleTimeString(undefined, { hour12: false })}`;
```

- `undefined` locale keeps the browser locale's default granularity
  (hour:minute:second); `hour12: false` forces the 24-hour cycle.
- Product note: widget now always renders 24-hour, deterministic across
  locales. Matches owner expectation (system is 24-hour); no locale-detection
  API exists in browsers for the OS clock preference, so locale-respecting
  behavior cannot recover the user's expectation here.

## Verify steps (for develop-tdd / validate-fix)

No JS test harness exists in the repo (single C# project in sln; precedent:
e8b9bc8 ran develop-tdd under its Visual-Slices/manual-verification
provision). Verification:

1. `node --check Jellyfin.Plugin.ActiveStreams/js/active-streams.js` — syntax green.
2. Node snippet: old expression renders `PM` under en-US; new expression
   renders 24-hour under en-US.
3. Preflight: `dotnet build -c Release` — 0 errors, 0 warnings.
4. Manual: reload Jellyfin dashboard, widget footer shows `Updated 13:05:00`
   style time (no AM/PM).

## Implications

- Patch bump (1.3.2) implied if released — version bump must touch both
  `Jellyfin.Plugin.ActiveStreams/Jellyfin.Plugin.ActiveStreams.csproj`
  (`<Version>`) and `build.yaml` (`version:`, 4-component).