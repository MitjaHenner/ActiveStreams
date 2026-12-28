---
bug_id: BUG-002
status: fixed
severity: low
scope: web
title: Widget labels DirectStream sessions as "Direct Play"
---

# BUG-002 — DirectStream sessions mislabeled as "Direct Play"

## Report

Owner requested porting the "Direct Stream" badge from Jellyfin-Enhanced
(upstream commit `51064707` — "fix(active-streams): label direct stream
sessions instead of calling them direct play") into this plugin.

## Location

`Jellyfin.Plugin.ActiveStreams/js/active-streams.js`:

- `buildBadgeElements()` else-branch (non-transcode path), ~line 600:
  every session that is not video-transcoding is labeled `"Direct Play"`.
- Badge CSS block, ~line 242: `.as-badge-direct` / `.as-badge-transcode` /
  `.as-badge-neutral` / `.as-badge-reason` — no style for a direct-stream
  state.

## RCA

Jellyfin `PlayState.PlayMethod` has three values: `DirectPlay`,
`DirectStream`, `Transcode`. `DirectStream` means the video stream is
direct (no video transcoding) but audio is being transcoded or remuxed —
it is **not** direct play. The widget's badge builder only branches on
`TranscodingInfo.IsVideoDirect === false`, so all `DirectStream` sessions
fall into the else-branch and get the green "Direct Play" badge, which is
misleading.

Upstream fix (51064707): branch on `ps.PlayMethod === 'DirectStream'` in
the else-branch and add a sky-blue badge style (`.je-as-badge-stream`:
`background: rgba(56,189,248,0.15); color: #7dd3fc;`). Upstream wraps the
label in its `JE.t()` i18n helper; this codebase has no i18n helper
(all labels are plain literals), so the port uses a plain
`"Direct Stream"` literal.

## Fix approach

Mirror upstream 51064707, adapted to this file's style (tabs, double
quotes, `as-` prefix):

1. CSS: add `.as-badge-stream { background: rgba(56,189,248,0.15);
   color: #7dd3fc; }` between `.as-badge-direct` and
   `.as-badge-transcode` (same order as upstream).
2. JS: in the else-branch of `buildBadgeElements()`, replace the
   unconditional "Direct Play" push with:
   `ps.PlayMethod === "DirectStream"` → blue "Direct Stream" badge,
   else → existing green "Direct Play" badge. `ps` is already in scope
   (`const ps = session.PlayState || {};` at the top of the function).

## Verify steps

No JS test harness exists in the repo (precedent: BUG-001 / e8b9bc8 ran
under the Visual-Slices/manual-verification provision). Verification:

1. `node --check Jellyfin.Plugin.ActiveStreams/js/active-streams.js` —
   syntax green.
2. Grep: `.as-badge-stream` present in CSS; `DirectStream` branch present
   in `buildBadgeElements()`; no other "Direct Play" label sites.
3. Preflight: `dotnet build -c Release` — 0 errors, 0 warnings.
4. Manual (requires rebuild — JS is an embedded resource baked into the
   DLL): reload Jellyfin dashboard, start a session that transcodes audio
   only (e.g. FLAC/DTS audio on a direct-play-capable video client) →
   blue "Direct Stream" badge; a true DirectPlay session → green
   "Direct Play" badge unchanged.

## Implications

- Patch bump (1.3.3) implied if released — version bump must touch both
  `Jellyfin.Plugin.ActiveStreams/Jellyfin.Plugin.ActiveStreams.csproj`
  (`<Version>`) and `build.yaml` (`version:`, 4-component).