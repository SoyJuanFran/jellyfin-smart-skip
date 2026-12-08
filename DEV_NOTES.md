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
- **Credits black frames**: `blackframe amount=0`, threshold 32, full-window binary search for start + end of the black roll; season `_searchStart` hint only. **Combined** with chromaprint when a black roll overlaps the chromaprint start (capped lead ≤100 s).
- **Chapters**: Intro Skipper default regexes (configurable); credits end at next chapter or **Preview** chapter (e.g. Vinland `Avance`). Toggle: **Use chapter markers** (default on).
- **Outro end**: preview chapter start; else chromaprint end when a post-credits scene remains; else file end (client still uses the 3 s rule for “next episode”).

FFmpeg: chromaprint uses `-ac 2`, `-fp_format raw`, `-loglevel error`, stderr drained with stdout; black-frame scans use `-loglevel info` and stderr only. `FfmpegConcurrencyGate` applies to both paths.

## CLI harness (`tools/SmartSkip.Cli`)

```text
dotnet run --project tools/SmartSkip.Cli -- analyze --reference D:\Apps\_ref\smartskip-reference.json [--series "Arcane"] --out D:\Apps\_ref\smartskip-cli-results.json
dotnet run --project tools/SmartSkip.Cli -- score --reference ... --results ...
```

Uses `D:\Jellyfin\Server\ffmpeg.exe`, one process at a time, cache under `D:\Apps\_ref\smartskip-cli-cache`.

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

Latest run (`smartskip-cli-results.json`):

| Series | Intro (found/IS, ≤2 s) | Credits start (found/IS, ≤2 s, ≤5 s, >5 s) | Outro end (≤2 s, ≤5 s, >5 s) | Harmful |
|--------|------------------------|-----------------------------------------------|------------------------------|---------|
| Arcane | 18/18, 18 | 18/18, 13, 2, 3 | 14, 4, 0 | 0 |
| Chainsaw Man | 12/12, 12 | 1/2, 1, 0, 0 (+3 extra outros) | 1, 0, 0 | 0 |
| Goblin Slayer | 12/12, 12 | 12/12, 10, 1, 1 | 12, 0, 0 | 1 |
| INVENCIBLE | 1/3, 1 | 32/32, 30, 0, 2 | 32, 0, 0 | 2 |
| Orphan Black | 10/10, 10 | 10/10, 9, 1, 0 | 9, 0, 1 | 0 |
| The Last of Us | 7/7, 6 | 7/7, 6, 0, 1 | 7, 0, 0 | 1 |
| Vinland Saga | 24/24, 24 | 24/24, 24, 0, 0 | 24, 0, 0 | 0 |
| **TOTAL** | **84/86**, **83** | **104/105**, **93**, **4**, **7** | **99**, **4**, **1** | **4** |

**Within 5 s on credits start (per series, episodes where IS has credits):** Arcane 15/18 (83%), Chainsaw 1/2, Goblin 11/12, INVENCIBLE 30/32, Orphan 10/10, TLOU 6/7, Vinland 24/24. Targets not fully met on Arcane / The Last of Us; harmful total 4 (goal ≤1).

### Disagreements with Intro Skipper (if any)

- **INVENCIBLE intros (S3–S4):** Only one of three reference intros detected; long cold opens / sparse chromaprint overlap — needs season-specific tuning or chapter markers (not in reference).
- **Chainsaw Man:** Reference lists credits on two episodes only; three episodes get black-frame outros with no IS credits (extras). Episode 12 credits missing vs IS — verify IS ground truth vs shared ED audio.
- **Harmful early outros:** Goblin Slayer S2E2, The Last of Us S2E3, INVENCIBLE S3E6/S4E6 — black roll or chapter boundary earlier than IS; review per file (may be IS keyframe refinement vs our black-frame start).
- **Arcane S1E3/E6, S2E3:** Credits start still >5 s vs IS (black-frame / combined tuning).