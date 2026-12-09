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
- **Black-frame-only outros**: plausibility filter (tail position, season median, max 4 min, ≥75 s unless in the last 2% of runtime).
- **Analysis version**: stored on each `ItemAnalysisRecord`; mismatch with `AnalysisVersion.Current` triggers re-analysis on the next scheduled scan.
- **Chapters**: Intro Skipper default regexes (configurable); credits end at the **next embedded chapter boundary** after the credits marker (not a distant Preview chapter found later in the file). Toggle: **Use chapter markers** (default on).
- **Outro end**: capped at chromaprint/chapter match end (`OutroEndPolicy`); preview chapter only **shortens** the outro; file end only when tail ≤10 s after the capped end. No auto-extend of fingerprint end to runtime except that short tail.
- **Intro consensus**: `EnforceSeasonIntroConsensus` in plugin config (default **on**). After `RefineIntroSelection`, `TryComputeIntroConsensus` + `ApplyIntroConsensus` run when the season has ≥3 pass-1 intros. Consensus uses a shared start+end cluster when ≥3 episodes align within ±3 s; otherwise **duration-only** (Arcane / Orphan Black–style variable offsets, constant length). Only clear outliers are changed: replace with a fingerprint candidate matching consensus when weak votes; trim end when start matches but end exceeds consensus+5 s; trim when duration > 1.4× consensus. Intros that already match consensus (overlap or duration) are kept. CLI: `analyze … --enforce-intro-consensus`. Ref7 with consensus on: **84/86** intros (≤2 s: **83**), **104/105** credits, harmful **2** (same as consensus off).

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
| 7-series harness | 84/86 | 83 | 104/105 | 101 | 2 (Arcane S1E3 outro, INVENCIBLE S1E7 intro per new scorer) |

Unit tests: **58** passing (`dotnet test -c Release` with `D:\Apps\Tools\dotnet10\dotnet.exe`).

### Per-series bench vs 9adade7 / production 12.4.0.2 (2026-12-09)

CLI `--series` runs under `D:\Apps\_ref\bench\iter\fix-*.json`, scored with `score --reference D:\Apps\_ref\smartskip-reference-full.json`. Columns: intro **found/IS** and **≤5 s** start; **harmful** count.

| Series | 12.4.0.2 intro | 9adade7 intro | **fix** intro | 12.4 harmful | 9adade7 harmful | **fix** harmful |
|--------|----------------|---------------|---------------|--------------|-----------------|-----------------|
| Demon Slayer (Kimetsu) | 6/6, 6 | 6/6, 6 | **6/6, 6** | 2 | 2 | **0** |
| One Punch Man | 29/29, 29 | 29/29, 29 | **29/29, 29** | 3 | 2 | **1** |
| Dragon Ball Daima | 18/19, 18 | 18/19, 18 | **18/19, 18** | 4 | 4 | **1** |
| One Piece | 212/224, 211 | 194/226, 193 | **205/226, 204** | 2 | 2 | 2 |
| Naruto Shippuden | 265/284, 264 | 259/284, 259 | **259/284, 259** | 8 | 4 | 4 |
| Naruto | 205/208, 205 | 204/208, 204 | **204/208, 204** | 2 | 2 | 2 |
| Sailor Moon | 46/46, 39 | 45/46, 38 | **45/46, 38** | 3 | 3 | 3 |
| Sailor Moon Super S | 39/39, 37 | 39/39, 37 | **39/39, 37** | 5 | 5 | 5 |
| La casa del dragón | 25/25, 25 | 25/25, 25 | **25/25, 25** | 2 | 2 | 2 |
| Arcane | 18/18, 18 | 18/18, 18 | **18/18, 18** | 1 | 1 | 1 |
| INVENCIBLE | 1/3, 1 | 1/3, 1 | **1/3, 1** | 1 | 1 | 1 |

Ref7 harness (`smartskip-reference.json`, full re-analyze): **84/86** intros (≤5 s **83**), **104/105** credits (≤5 s start **101**), harmful **2** — unchanged vs 9adade7 target.

**Still open:** intro consensus still drops some long-anime intros vs 12.4.0.2 (One Piece −7 vs prod, Shippuden −6); Sailor Moon / Super S intro end overshoot; Shippuden S13E6/S22 outros, La casa S1E8/S2E2 outros, Naruto S2E22/S2E36, INVENCIBLE S1E7, One Piece S28E12–13, OPM S2E8, remaining Daima outros; black-frame-only long outros; full-library merge re-score.