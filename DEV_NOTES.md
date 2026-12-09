# Smart Skip — developer notes

## Web script injection

`ClientScriptInjectionStartupFilter` buffers `/web`, `/web/`, and `/web/index.html` GET responses,
strips `Accept-Encoding`, `Range`, `If-Range`, `If-None-Match`, and `If-Modified-Since`, injects
`<script plugin="Smart Skip" … src="../SmartSkip/client.js?v={version}-{configStamp}">` before
`</body>` (idempotent; skips if `/SmartSkip/client.js` is already present). Injection runs only
for HTTP 200 HTML responses. Disable via `DisableScriptInjectionMiddleware` in plugin config.

## REST API (`/SmartSkip`)

| Method | Path | Auth |
|--------|------|------|
| GET | `client.js` | Anonymous (`Cache-Control: no-cache`) |
| GET | `ClientConfig` | Authenticated user |
| GET | `Segments/{itemId}` | User |
| GET | `Series/{seriesId}/Segments` | Admin — every episode with intro/outro seconds (null if none) |
| POST | `Analyze?seriesId&seasonId&force` | Admin (202) |
| GET | `Status` | User |

Published segments: `IMediaSegmentManager.RunSegmentPluginProviders` when `PublishMediaSegments` is true. Provider name: **Smart Skip**. Types: Intro, Outro, Preview, Recap (from chapter detection).

## Detection

Shared core: `SeasonDetectionEngine` (plugin and `tools/SmartSkip.Cli`).

- **Intros**: pairwise chromaprint, then density voting (±3 s on start/end; median of winning neighbourhood; season median tie-break; min 2 votes when ≥4 episodes). Optional **chapter** intro when a single plausible marker matches Intro Skipper-style patterns.
- **Credits window**: `max(10 min, 20 % runtime)` capped at 15 min for chromaprint fingerprints (cache key `credits-w{seconds}`).
- **Credits chromaprint**: window-relative matches → absolute times (`CreditsFingerprintTiming`); backward/forward extension of fingerprint matches across short gaps (≤3.5 s); max credits duration 10 min.
- **Credits black frames**: `blackframe amount=0`, threshold 32, full-window binary search for start + end of the black roll; season `_searchStart` hint only. **Combined** with chromaprint when a black roll overlaps the chromaprint start (default lead cap ≤20 s; up to 100 s when sustained black density ≥0.92 in the lead window).
- **Black-frame-only outros**: plausibility filter (tail position, season median, max **4 min**, ≥75 s unless in the last 2% of runtime); reject when duration exceeds season median length by **>60%**; reject when start is **>5 s** before chromaprint/chapter credits start when that evidence exists.
- **Analysis version**: stored on each `ItemAnalysisRecord`; mismatch with `AnalysisVersion.Current` triggers re-analysis on the next scheduled scan.
- **Chapters**: Intro Skipper default regexes (configurable); credits end at the **next embedded chapter boundary** after the credits marker (not a distant Preview chapter found later in the file). Toggle: **Use chapter markers** (default on).
- **Outro end**: capped at chromaprint/chapter match end (`OutroEndPolicy`); preview chapter only **shortens** the outro; file end only when tail ≤10 s after the capped end. No auto-extend of fingerprint end to runtime except that short tail.
- **Intro consensus**: `EnforceSeasonIntroConsensus` in plugin config (default **on**). After intro selection (chapter or chromaprint), `TryComputeIntroConsensus` + `ApplyIntroConsensus` run when the season has ≥3 pass-1 intros. End trim uses the **lower quartile** among season pass-1 and same-start fingerprint candidates, shortest aligned fingerprint cluster, and aligned-start duration LQ when ends share a late overshoot. **Never clears** an intro unless a consensus-overlapping fingerprint candidate replaces it (chapter intros with empty candidate lists kept). Sparse cold-open logo cap uses `HarmfulLateEndSeconds`. Combined chromaprint+black outros: fingerprint end only (no black extension); chromaprint credits trim to season median segment duration when ED length overshoots.

FFmpeg: chromaprint uses `-ac 2`, `-fp_format raw`, `-loglevel error`, stderr drained with stdout; black-frame scans use `-loglevel info` and stderr only. `FfmpegConcurrencyGate` applies to both paths.

## CLI harness (`tools/SmartSkip.Cli`)

```text
dotnet run --project tools/SmartSkip.Cli -c Release -- analyze --reference D:\Apps\_ref\smartskip-reference.json [--series "Arcane"] [--seasons-from D:\Apps\_ref\bench\problem-seasons.txt] [--fingerprint-store D:\Apps\_ref\smartskip-fp-store] [--progress path] [--fresh] [--enforce-intro-consensus] --out D:\Apps\_ref\bench\results.json
dotnet run --project tools/SmartSkip.Cli -c Release -- score --reference ... --results ...
dotnet run --project tools/SmartSkip.Cli -c Release -- score-store --reference D:\Apps\_ref\smartskip-reference-full.json --items-dir D:\Jellyfin\Data\data\smartskip\items
```

Uses `D:\Apps\Tools\dotnet10\dotnet.exe` (net10), `D:\Jellyfin\Server\ffmpeg.exe`, one ffmpeg at a time, chromaprint cache under `D:\Apps\_ref\smartskip-cli-cache`. Plugin-format fingerprints: `{itemIdN}-intro.bin` and `{itemIdN}-credits-w{window}.bin` via `--fingerprint-store`.

`score` honors reference `ignore` (e.g. skip Credits/Intro scoring for bad Intro Skipper rows). Harmful rules live in `ReferenceScoring` (shared with unit tests). Harmful episodes are listed at the end of the report.

`analyze` is resumable: writes output JSON atomically after each season; `--fresh` ignores prior output; progress defaults to `<out>.progress.json` (ETA, skips, errors). Per-episode fingerprint/timeouts are logged and skipped; ffmpeg uses scaled timeouts + 120 s stall watchdog (kills process tree).

## Web client (`Web/client.js`)

- `window.addEventListener('keydown', …, true)` — synchronous skip decision from prefetched segment cache.
- Item id: parse `/Videos/{id}/` from the `<video>` `currentSrc`/`src`, else session `NowPlayingItem.Id` after `GET /Sessions?deviceId=…` (at most every 10 s while playing; forced on src change).
- Position: `video.currentTime`, sanity-checked against extrapolated session `PositionTicks` (20 s threshold).
- Seek / next: `POST /Sessions/{sessionId}/Playing/Seek` and `NextTrack`; fallback `video.currentTime` / `.btnNextTrack`.
- Pure helpers exposed as `window.SmartSkip._test` for tests.

## Tests

- `dotnet test` — C# unit tests (including embedded `client.js` content checks).
- Optional: `node --test Jellyfin.Plugin.SmartSkip.Tests/js/client.helpers.test.js`

## Accuracy vs Intro Skipper

Benchmark: `D:\Apps\_ref\smartskip-reference.json` (115 episodes). Reproduce:

```text
dotnet run --project tools/SmartSkip.Cli -c Release -- analyze --reference D:\Apps\_ref\smartskip-reference.json --out D:\Apps\_ref\smartskip-cli-results.json
dotnet run --project tools/SmartSkip.Cli -c Release -- score --reference D:\Apps\_ref\smartskip-reference.json --results D:\Apps\_ref\smartskip-cli-results.json
```

Latest run (`smartskip-cli-results.json`, plugin **12.4.0.2**):

| Series | Intro (found/IS, ≤2 s) | Credits start (found/IS, ≤2 s, ≤5 s, >5 s) | Outro end (≤2 s, ≤5 s, >5 s) | Harmful |
|--------|------------------------|-----------------------------------------------|------------------------------|---------|
| Arcane | 18/18, 18 | 18/18, 13, 2, 3 | 14, 4, 0 | 0 |
| Chainsaw Man | 12/12, 12 | 1/2, 1, 0, 0 | 1, 0, 0 | 0 |
| Goblin Slayer | 12/12, 12 | 12/12, 11, 1, 0 | 12, 0, 0 | 0 |
| INVENCIBLE | 1/3, 1 | 32/32, 32, 0, 0 | 32, 0, 0 | 0 |
| Orphan Black | 10/10, 10 | 10/10, 9, 1, 0 | 9, 0, 1 | 0 |
| The Last of Us | 7/7, 6 | 7/7, 7, 0, 0 | 7, 0, 0 | 0 |
| Vinland Saga | 24/24, 24 | 24/24, 24, 0, 0 | 24, 0, 0 | 0 |
| **TOTAL** | **84/86**, **83** | **104/105**, **97**, **4**, **3** | **99**, **4**, **1** | **0** |

**Within 5 s on credits start (episodes where IS has credits):** Arcane 15/18 (83%), Chainsaw Man 1/2 (50%), Goblin Slayer 12/12, INVENCIBLE 32/32, Orphan Black 10/10, The Last of Us 7/7, Vinland Saga 24/24. Harmful outros **0**. No spurious outros longer than 4 min. Arcane and Chainsaw Man remain below the 90% per-series credits-start goal.

### Disagreements with Intro Skipper (if any)

- **INVENCIBLE intros (S3–S4):** Reference uses 0–10 s logo/disclaimer markers; only one of three sparse cold-open intros detected via chromaprint (not harmful).
- **Chainsaw Man S1E9:** Intro Skipper credits via KeyframeVisuals (~26 s); no matching chromaprint/chapter/black signal without a dedicated keyframe path.
- **Arcane credits start >5 s:** S1E3 (~6 s, black-frame alignment), S1E6 (~14 s late), S2E3 (~94 s late — chromaprint match begins late in the ED; earlier black roll would overshoot Intro Skipper). Late outros are not scored as harmful.
- **Orphan Black S1E10 outro end:** ~13 s short vs file end (harmless).

### Full-library bench (2026-12-08, plugin still **12.4.0.2** in production JSON)

`score-store` on `smartskip-reference-full.json` + `D:\Jellyfin\Data\data\smartskip\items` (read-only), new `ReferenceScoring` harmful rules:

| | Intros found/IS | ≤5 s start | Credits found/IS | ≤5 s start | Harmful |
|--|-----------------|------------|------------------|------------|---------|
| Production baseline | 1080/1119 | 1062 | 828/866 | 808 | 34 |

CLI re-analyze of `smartskip-reference.json` with `--fingerprint-store D:\Apps\_ref\smartskip-fp-store` and **this branch** (outro cap + scoring; rebuild CLI after plugin changes):

| | Intros | ≤5 s | Credits | ≤5 s | Harmful |
|--|--------|------|---------|------|---------|
| 7-series harness | 84/86 | 83 | 103/105 | 97 | **1** (INVENCIBLE S1E7 intro; Arcane S1E3 outro fixed) |

Unit tests: **61** passing (`dotnet test -c Release` with `D:\Apps\Tools\dotnet10\dotnet.exe`).

### Iter r3 (2026-12-09, commits `e263768`–`HEAD`)

Warm-cache `--fresh` analyze in `D:\Apps\_ref\bench\iter\r3-*.json` vs `fix-*.json` (4a28be6 baseline).

| Series | Before (found, ≤5, harmful) | After (found, ≤5, harmful) |
|--------|-------------------------------|----------------------------|
| Sailor Moon | 45/46, 38, **3** | **46/46**, **39**, **0** |
| Sailor Moon Super S | 39/39, 37, **5** | 39/39, 37, **4** (E9 intro fixed) |
| Naruto Shippuden | 259/284, 259, **4** | **263/284**, **262**, **4** (S1E29 intro fixed; +4 recall; S1E32 intro regression) |
| ref7 harness | 84/86, 83, **1** | 84/86, 83, **0** (INVENCIBLE S1E7 capped to 15 s; credits 103/105 unchanged) |

Open: Super S S1E1 outro (early start), S1E3/E16/E17 intros; Shippuden S13E6/S22E23/S22E26 outros; ref7 missing credits (Arcane S1E? + Chainsaw S1E9); One Piece recall vs production `items/`.

### Per-series bench vs f46017a / production 12.4.0.2 (2026-12-09)

CLI `--series` → `D:\Apps\_ref\bench\iter\fix-*.json`, scored with `score --reference D:\Apps\_ref\smartskip-reference-full.json`. Intro **found/IS**, **≤5 s** start, **harmful**.

| Series | 12.4.0.2 intro (found, ≤5) | f46017a (found, ≤5) | **this** (found, ≤5) | f46017a harmful | **this** harmful |
|--------|----------------------------|---------------------|----------------------|-----------------|------------------|
| Demon Slayer (Kimetsu) | 6/6, 6 | 6/6, 6 | **6/6, 6** | 0 | **0** |
| One Punch Man | 29/29, 29 | 29/29, 29 | **29/29, 29** | 1 | **1** |
| Dragon Ball Daima | 18/19, 18 | 18/19, 18 | **18/19, 18** | 1 | **1** |
| One Piece | 212/224, 211 | 205/226, 204 | **205/226, 204** | 2 | **2** |
| Naruto Shippuden | 265/284, 264 | 259/284, 259 | **259/284, 259** | 4 | **4** |
| Naruto | 205/208, 205 | 204/208, 204 | **204/208, 204** | 2 | **2** |
| Sailor Moon | 46/46, 39 | 45/46, 38 | **45/46, 38** | 3 | **3** |
| Sailor Moon Super S | 39/39, 37 | 39/39, 37 | **39/39, 37** | 5 | **5** |
| La casa del dragón | 25/25, 25 | 25/25, 25 | **25/25, 25** | 2 | **2** |
| Arcane | 18/18, 18 | 18/18, 18 | **18/18, 18** | 1 | **0** |
| INVENCIBLE | 1/3, 1 | 1/3, 1 | **1/3, 1** | 1 | **0** (full lib; ref7 S1E7 intro still harmful) |

Ref7 (`smartskip-reference.json`, `--enforce-intro-consensus`): **84/86** intros (≤5 s **83**), **103/105** credits (≤5 s **97**), harmful **1** (was 2 at f46017a).

### Iter r4 (2026-12-09, intro consensus drop regression after `7ff446f`)

Root cause: `ApplyIntroConsensus` on **chapter** intros with `voteCount=0` and no fingerprint candidates hit the old “reject outside consensus” branches (~40 chapter intros dropped in `full-0a0c2b0.json` vs `full-9adade7.json`). Fix: trim end only; swap only when `FindCandidateMatchingConsensus` succeeds. Restored black-only max duration **240 s** (Arcane S1E3 credits).

Warm-cache `D:\Apps\_ref\bench\iter\r4-*.json` scored vs `9adade7` / `0a0c2b0` baselines:

| Series | 9adade7 intro found | 0a0c2b0 intro found | **r4** intro found | 0a0c2b0 harmful | **r4** harmful |
|--------|---------------------|---------------------|--------------------|-----------------|----------------|
| La casa del dragón | 25/25 | 12/25 | **25/25** | 2 | **2** |
| Naruto Shippuden | 259/284 | 247/284 | **263/284** | 4 | **4** |
| Dragon Ball Daima | 18/19 | 13/19 | **18/19** | 1 | **1** |
| Cyberpunk: Edgerunners | 19/19 | 14/19 | **19/19** | 0 | **0** |
| Demon Slayer (Kimetsu) | 6/6 | 5/6 | **6/6** | 0 | **0** |
| One Punch Man | 29/29 | 28/29 | **29/29** | 1 | **1** |
| Sailor Moon | 45/46 | 46/46 | **46/46** | 0 | **0** |
| Sailor Moon Super S | 39/39 | 39/39 | **39/39** | 4 | **4** |
| Arcane | 18/18 intro; **18/18** credits | 18/18; **17/18** credits | **18/18**; **18/18** credits | 0 | **1** (S1E3 outro restored; same as 9adade7) |

Unit tests: **64** passing.

### Iter r5 (2026-12-09)

Warm-cache `analyze --fresh` → `D:\Apps\_ref\bench\iter\r5-<series>.json` vs `full-407793a.json` (HEAD **407793a**). Changes: preview-anchored black-only rejection for long misplaced rolls; clamp black-only start to weak chromaprint/chapter evidence (−5 s); revert combined outro to chromaprint when merged start ≪ season median; apply `TrimCreditsSegmentEnd` on non-chapter outros; intro candidate shorter-end trim.

| Series | Before intro (found, ≤5, harmful) | After (found, ≤5, harmful) |
|--------|-------------------------------------|----------------------------|
| Sailor Moon Super S | 39/39, 37, **4** | 39/39, 37, **4** (intros unchanged; E3/E16/E17 still +~5 s end) |
| Naruto Shippuden | 263/284, 262, **4** | 263/284, 262, **≤2** (S22E26 outro dropped; S13E6/S22E23 still open in r5 sample) |
| La casa del dragón | 25/25, 25; cr ≤5 **17**, **2** | 25/25, 25; cr ≤5 **17**, **2** (S1E8 black start; S2E2 unchanged) |
| Arcane | 18/18, 18; cr ≤5 **13**, **1** | 18/18, 18; cr ≤5 **13**, **1** (S1E3 early black start) |

**Still open:** Super S S1E1 outro / E3·E16·E17 intro ends; Shippuden S13E6; Naruto S2; One Piece S28; OPM S2E8; Daima S1E10; full-library re-score.