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
| GET | `ClientConfig` | Authenticated user (`skipKey`, intro/credits enable, `showSkipButton`, auto-skip) |
| GET | `Segments/{itemId}` | User |
| GET | `Series/{seriesId}/Segments` | Admin — every episode with intro/outro seconds (null if none) |
| POST | `Analyze?seriesId&seasonId&force` | Admin (202) |
| GET | `Status` | User |

Published segments: `IMediaSegmentManager.RunSegmentPluginProviders` when `PublishMediaSegments` is true. Provider name: **Smart Skip**. Types: Intro, Outro, Preview, Recap (from chapter detection).

**Web client skip** (`Web/client.js`): fetches **only** `GET SmartSkip/Segments/{itemId}` (not `MediaSegments/`). Intro/credits enable toggles gate manual skip, OSD button, and auto-skip. OSD button: bottom-right above controls (`smart-skip-segment-button`).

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
- **Localization (12.4.0.5+)**: OSD label built like Jellyfin’s media-segment skip (`MediaSegmentSkipPrompt` + `MediaSegmentType.Intro|Outro` via `window.Globalize.translate` when loaded). Toasts use embedded strings. Locale order: `Globalize.getCurrentLocale()`, `ApiClient.getCurrentUser().Configuration.DisplayLanguage`, `localStorage` `jellyfin_settings` / `userSettings` / `language`, `document.documentElement` `data-culture` or `lang`, `navigator.language`, then `en-us`. Embedded fallbacks: en, es (+ es-ES / es-419 / es-MX), ca, gl, eu, pt-BR, pt-PT, fr, de, it, nl, pl, sv, nb, da, fi, cs, ru, ja, zh-CN/TW, ko. Config page labels remain English.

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

### Iter r5 (2026-12-09) — reapplied after NRE fix

Full library (`bench-full.ps1`, warm cache): **1476/1476** analyzed, **0** skipped. **harmful 15** (was **16** at `6ae6562`). Production regressions unchanged vs `6ae6562`: INVENCIBLE credits≤5 **32→30**, Arcane credits≤5 **15→13**, Naruto Shippuden intros **265→263**, credits≤5 **264→262**.

Changes: preview-anchored black-only rejection; clamp black/combined start to weak chromaprint evidence (−5 s); combined→chromaprint fallback only when black lead pulled start **>20 s** before season median; `TrimCreditsSegmentEnd` on black/combined only; intro shorter-end trim + `TrimColdOpenFingerprintOvershoot` (fingerprint LQ of start≤1.5 s candidates). **NRE fix:** `TimeRangeSeconds` is a class — `FirstOrDefault(default(TimeRangeSeconds))` was null; use `FirstOrDefault()` + null check.

**Still open:** Super S S1E1/E3·E16·E17; La casa S1E8/S2E2 early outros; Shippuden/Naruto/OP/OPM/Daima harmful rows; INVENCIBLE S1E7 intro; Arcane S1E3 outro; Shippuden regression vs production.

### Iter r6 (2026-12-09, `afaa2d1`) — preview-anchored black credits relocation (attempt, reverted)

**CLI debug (`debug-credits`):** S22E23 black roll **1034.51→1205.01** (preview chapter **1174.965**); S22E26 black **1106.71→1204.96** (preview **1174.965**); E26 weak chromaprint candidato **~1066** (Intro Skipper **1066–1088**).

**Causa:** Tras cap en preview, `BlackFrameOnlyCreditsFilter` rechaza E23 (roll largo **>70 s** y gap **>100 s** antes del preview) y E26 (duración cap **~69 s** **<75 s** sin chromaprint “fuerte”). Reubicación **preview−L** necesita **L≈23 s** (fin IS junto al preview, p. ej. E23 **1150–1173**), no la mediana global de segmento.

**Pares en temporada:** En S22 casi ningún outro en pass1 alineado con preview (**<3** candidatos pareados por chromaprint en el mismo `seasonId`); sin **≥3** pares post-MAD la spec mantiene el drop. Mediana de longitud mezclando otros arcos (S13) sigue siendo riesgo; la mediana debe ser solo de créditos con fin en preview.

**Gate (bench-full):** prototipo relocation + MAD + excepción duración peer-**L** subió **harmful 15→17** (nuevo **Shippuden S14E11** outro; créditos NS **196→195**) sin recuperar S22E23/E26 → **`git checkout -- .`**. Siguiente: precalcular pares (candidatos chromaprint con fin ≤5 s antes del preview o cola al EOF) antes de afirmar **≥3**; reubicación solo si el tramo reubicado pasa `IsPlausible` con **L** como `seasonMedianCreditsSegmentDurationSeconds`; E26 probablemente necesita usar el rango débil completo (no solo inicio) sin extender fin hasta preview si IS acaba **~1088**.

### Iter r7 (2026-12-09) — black-roll EOF anchor + CLI intro peer support

**Causa común (early outro):** `blackframe` empieza en fade/negro previo al tema de créditos; `TrimCreditsSegmentEnd` solo acortaba desde el inicio (o no corría si `|start−mediana|>30` / sin mediana chromaprint en la temporada). **Fix:** mediana de segmento desde pass1 + duraciones black ya vistas; si el rollo es largo y el fin está cerca del EOF (`runtime−12 s`), anclar `start = end − medianaSegmento`. **debug-credits:** La casa S1E8 **3914→3973** (IS **3969**); S2E2 sigue **4049** (~9 s, sin mediana black en S2E2). **Arcane S1E3** end recortado, start negro **2345** (~6 s). Super S S1E1 sigue chromaprint **1325** (~7 s).

**B:** `debug-intro-match --reference --item-id`; `ComputeIntroPeerSupportPerSecond` + `TrimIntroEndByFingerprintPeerSupport` (INVENCIBLE S1E7 intro sin cambio en gate).

**Gate (`afaa2d1`+r7 dirty):** skipped **0**, harmful **14** (era **15**; cae La casa S1E8). REGRESSION sin líneas nuevas vs baseline r5.

### Iter r8 (2026-12-09, `6245873` base) — preview black relocation + weak chromaprint + cold-open trim (reverted)

**Tarea 1 (Shippuden S22):** `debug-credits` confirma rollo **1034→1205** (preview **1174.965**). Prototipo: reubicación preview−L (`TryBuildPreviewAnchoredBlackCredits` / consenso inicio cola), aceptación `IsPlausible` con duración anclada a mediana de segmento, weak chromaprint solo tras rollo preview (sin ≥3 pares), `PreferWeak` si fin débil **≪** preview (E26). **Resultado:** S14E11 deja de ser harmful; S22E23/E26 siguen sin outro en JSON (reubicación no aplica si mediana segmento global ≠ ~23 s o sin candidatos &lt;30 s); S13E6 sigue harmful.

**Tarea 2 (INVENCIBLE S1E7):** `debug-intro-match` → soporte par **8/8 hasta t+12** (pares comparten cold-open Amazon+Disclaimer); trim por soporte no corta a 10 s. Recorte short-cluster en `TrimColdOpenFingerprintOvershoot` sin candidatos ≤12 s; capítulo temprano (Scene 3 **15 s**) aún harmful vs IS **10 s**. **Pendiente:** fin logo alineado a pares con intro principal desplazada o fin capítulo Disclaimer+5 s de forma general.

**Gate (`bench-full`, dirty):** skipped **0**, harmful **13** (mejora vs **14** best), `VS_BEST: WORSE` (La casa intros **25→22**, INVENCIBLE intros **1→0**), REGRESSION sin mejoras requeridas → **`git checkout -- .`** (código).

### Iter r9 (2026-12-09, `797c326`)

**Tarea 1 (HotD S2E2):** `debug-credits` black **4049.7→4134.7** (IS inicio **4058.7**). Temporada S2 sin mediana de segmento chromaprint en pass1 → post-pase `RetrimTailBlackOutrosBySeasonMedian` (solo si `medianCreditsSegmentDuration==0`) ancla inicio a `runtime−mediana(colas black)` → **~4056 s**. One Punch Man sin cambio (temporada con pass1 chromaprint). Harmful **14→13** (cae La casa S2E2).

**Tarea 2 (outro EOF):** `OutroEndPolicy.Apply(..., blackFrameCreditsEvidence)` extiende fin a `runtime` cuando el outro black/combined ya está en cola (≤12 s) y no hay capítulo Preview antes del EOF (−3 s). INVENCIBLE `outroEnd≤5` **28→29** vs producción; Cyberpunk/Arcane sin empeorar serie.

**Tarea 3 (intro fin):** `SnapIntroEndNearSeasonMedianBoundary` (cortes de capítulo ±8 s del fin mediano de temporada). Super S S1E3/E16/E17 e INVENCIBLE S1E7 siguen harmful (sin capítulo OP útil o fingerprint compartido).

**Tarea 5 — auditoría referencia (harmful 13):** episodios donde la evidencia sugiere referencia Intro Skipper incorrecta:

| Episodio | Veredicto | Evidencia |
|----------|-----------|-----------|
| Arcane S1E3 outro | **Inconcluso** (referencia plausible) | Black **2345.8–2557.9**; IS **2351.9–2553.9**; nuestro **2345.8–2466.1** (fin recortado). Sin capítulos embebidos. |
| Dragon Ball Daima S1E10 outro | Referencia **correcta** | Capítulos Credits Start/End **1361–1421**, Preview **1425**; IS **1361–1421**; nuestro fin **1430.7** (post-EOF capítulo). |
| INVENCIBLE S1E7 intro | Referencia **correcta** | IS **0–10**; capítulos Amazon **0**, Disclaimer **5**, Scene 3 **15**; nuestro **0–15.85** (chromaprint cold-open). |
| Naruto S2E22 intro | **Inconcluso** | IS **0–82.73**, nuestro **0–87.78**; sin capítulos en referencia. |
| Naruto S2E36 outro | **Inconcluso** | IS **1263.96–1352.26**, nuestro **1264.13–1360.83**; sin capítulos. |
| Naruto Shippuden S13E6 outro | **Inconcluso** | IS **755–818**, nuestro **736–792** (combined); capítulo Preview **1175** (lejos del ED). |
| Naruto Shippuden S1E32 intro | Referencia **correcta** | IS **203.1–302.9** (OP estándar); nuestro **39.4–60.0** (falso positivo temprano); sin capítulos. |
| One Piece S28E12 intro | Referencia **correcta** | IS **103.7–159.0**; nuestro **0–52.9**; sin capítulos — desajuste de detección, no referencia. |
| One Punch Man S2E8 outro | Referencia **correcta** | Capítulos ED **1335.6**, PV **1425.5**; IS fin **1425.55**; nuestro fin **1431.05** (más allá del PV). |
| Super S S1E1 outro | **Inconcluso** | IS inicio **1332.9**, nuestro **1325.5** (chromaprint); sin black en salida analyze. |
| Super S S1E3/E16/E17 intro | Referencia **correcta** | IS fines **~106 s** alineados entre episodios; nuestros **~111 s** (overshoot fingerprint compartido). |

**Gate (`797c326`):** skipped **0**, harmful **13**, `VS_BEST: NO_SERIES_WORSE`, harmful &lt; best **14** → **commit+push**, `best.txt` **797c326**.

### Iter r10 (2026-12-09) — outro EOF tail cap

**Tarea A (outro vs 12.4.0.2):** Episodios con fin de outro **&gt;5 s** respecto a IS: Cyberpunk **S2E3/S2E8** (Chapter; cola **10.7–14.8 s**; fin capado por `ResolveMatchedCreditsEnd` + `TailExtensionCapSeconds` **10**), Arcane **S2E3** (Combined; cola **12.9 s**; EOF r9 no aplica porque `outro.End` &lt; `runtime−12`), INVENCIBLE **S1E5/S2E5/S4E1** (Chapter/Combined; cola **13–15 s**). S1E3 Arcane sigue fin recortado (no es cola EOF). **Causa común:** cola post-capítulo/fingerprint **&gt;10 s** sin extensión al EOF. Prototipo cap global **15** → regresión masiva Vinland S2 (preview **Avance** + cola ≤15 s). **Fix:** `ResolveMatchedCreditsEnd` extiende a `runtime` si capítulo Credits llega al EOF y chromaprint queda ≤**15 s** antes; `ContinuousTailEvidenceSeconds` **13** solo para ruta black/combined en cola.

**Tarea B (intro fin Super S / INVENCIBLE S1E7):** ffmpeg `blackframe` (85 %, ±8 s del fin mediano de intro) en Super S **S1E3** sin negro útil; **S1E16** negro ~**112.5 s** (IS **106 s**) — snap no alcanzaría ≤5 s; sin capítulos OP. INVENCIBLE S1E7: cold-open compartido (r9). **Sin cambio de código** (evidencia insuficiente).

### Iter r11 (2026-12-09, `ad83d1f`)

**Tarea 1 (outro vs preview):** Tras `OutroEndPolicy.Apply` recortaba al preview, `TailExtensionCapSeconds` (**10**) volvía a extender al `runtime` si la cola era corta (Daima **S1E10** fin **1430.7** con preview **1425**; OPM **S2E8** fin **1431.05** con **PV 1425.5**). **Fix:** tope de extensión de cola = `min(runtime, previewStart)` cuando hay capítulo preview tras el outro. Patrón preview en referencia: **Preview**, **Preview Start**, **PV**, **Avance**, **Next time/on** (regex existente en config).

**Tarea 2 (intro FP):** Prototipo consenso por mediana robusta de inicio + rechazo/swap y “delayed intro” aislado (OP **S28E12**) regresó intros masivas (**Shippuden 263→253**, **One Piece 214→205**) o nuevos harmful (**S28E8–E11**). **Revertido**; Shippuden **S1E32** y OP **S28E12** siguen harmful.

**Tarea 3 (regresiones 12.4.0.2):** Sin cambio adicional; siguen **INVENCIBLE** credits≤5 **32→30**, **Arcane** **15→13** y outroEnd **18→17**, **Shippuden** intros **265→263**, intro≤5 **264→262**, credits **196→194**, total credits≤5 **808→805** (contexto `score-store-12402.txt` / `full-69a5048.json`).

**Gate (`ad83d1f`):** skipped **0**, harmful **11** (era **13**), `VS_BEST: NO_SERIES_WORSE` → **commit+push**, `best.txt` **ad83d1f**.

### Iter r12 (2026-12-09) — regresiones vs producción 12.4.0.2 (auditoría)

Script: `D:\Apps\_ref\bench\diff-regression-r12.ps1` → `diff-regression-r12.json` (prod `score-store` + `full-ad83d1f.json` vs `9adade7` / `407793a`).

| Episodio | Tipo regresión vs prod | Prod / ad83 (inicio créditos Δ) | Cuándo se perdió (snapshots) | Causa (debug-credits / fuente) |
|----------|------------------------|----------------------------------|------------------------------|--------------------------------|
| **Naruto Shippuden S6E6** | intro perdido | prod intro **293–326**; ad83 sin intro | Nunca en `9adade7` | OP estándar no votada en S6 (solo outro chromaprint); prod 12.4.0.2 sí publicó intro. |
| **Naruto Shippuden S6E7** | intro perdido | prod intro OK; ad83 sin intro | `9adade7` tenía intro; `407793a` no | Caída entre **9adade7→407793a** (consenso / refinado intro en temporada densa). |
| **Naruto Shippuden S22E23** | créditos perdidos | prod outro; ad83 sin outro | `9adade7` black **1034→1174** (preview); ad83 drop | `BlackFrameOnlyCreditsFilter` + capítulo preview **1174.965** (rollo largo antes del preview; r6). |
| **Naruto Shippuden S22E26** | créditos perdidos | prod outro; ad83 sin outro | Igual S22E23 | Mismo patrón S22 (weak chromaprint **~1066** no rescata tras filtro black). |
| **Arcane S2E1** | credits≤5 | IS Δ prod **~1.3 s**; ad83 **~88.7 s** | `9adade7` **2224** Combined; `407793a`+ **2312** Combined | Black **2224** (`debug-credits`); chromaprint **~2312**. Lead **~88 s** sin densidad ≥0.92 → `CombineChromaprintAndBlackFrame` no ancla al negro; `TrimCreditsSegmentEnd` puede acercar inicio al match tardío con fin en EOF. |
| **Arcane S2E2** | credits≤5 | prod **~0.2 s**; ad83 **~93 s** | Igual S2E1 | Mismo patrón S2 Arcane. |
| **INVENCIBLE S3E1** | credits≤5 | prod **~0.1 s**; ad83 **~45.5 s** | `9adade7` ≤5 Combined **2753**; ad83 **2799** | Black **2754** (`debug-credits`); inicio Combined empujado ~45 s tarde vs prod. |
| **INVENCIBLE S4E5** | credits≤5 | prod **~1 s**; ad83 **~38 s** | `9adade7` ≤5; `407793a`+ tarde | Combined; mismo desajuste black vs chromaprint tardío. |

**Intentos r12 (revertidos, `wip-r12-trim-credits.patch`):**

1. `TrimCreditsSegmentEnd`: no anclar `start=end−medianSeg` si el inicio ya está alineado con la mediana de temporada → no movió Arcane S2E1 (sigue **2312**).
2. `CreditsSegmentMerge`: usar `blackFrame.Start` cuando lead ∈ (20, 100] s → subió **harmful 11→17** (falsos tempranos en Naruto/Sailor).

**Siguiente causa común a priorizar:** créditos **Combined** con lead negro **>20 s** sin densidad sostenida — recuperar inicio de negro cuando el rollo llega al match chromaprint **sin** relajar el cap de 20 s global (p. ej. solo si `TrimCreditsSegmentEnd` o el fin publicado está en EOF y el negro está a ≤5 s de IS). Shippuden S22 y intros S6 son ejes distintos (preview-black / consenso intro).

**Gate:** sin cambio de código; **best** sigue **`ad83d1f`**.

### Iter r13 (2026-12-09)

**Tarea 1 (Combined credits, Arcane/INVENCIBLE):** `debug-credits` confirma negro temprano (Arcane S2E1 **2224** vs chromaprint **~2312**; lead **>20 s** sin densidad ≥0.92). Prototipo: mediana de duración de segmento de créditos “confidentes” (pass1 chromaprint + capítulos de temporada) confirma rollo negro → anclar inicio; omitir cap dañino / Trim / fallback de consenso cuando aplica. **Gate:** harmful **11** sin mejora; S2E1 siguió tarde (fallback consenso + mediana pass1 sin capítulos en ref7). Patch **`wip-r13-combined-credits-median.patch`**; código revertido.

**Tarea 2 (Shippuden S6E7 intro):** `debug-intro-match` → OP **89.76–178.9** válida; perdida por `TrimIntroOvershoots` recortando el fin a un candidato falso **<15 s**. **Fix:** no recortar por `peerMinEnd`/`peerLqEnd` por debajo de `DefaultMinimumIntroDuration`; devolver el intro original si el fin consensuado queda demasiado corto. **Gate:** skipped **0**, harmful **11**, `VS_BEST: NO_SERIES_WORSE`, regresión prod **Shippuden intros 265→263** recuperada (**1082** intros, **1064** ≤5) → ver commit r13.

### Iter r15 (2026-12-09)

**Tarea 0 (intro fin, sin `ReferenceScoring` en detección):** Reescritura de `wip/r14-intro-snap` (9c345fe): se rechaza el snap `medianDur − HarmfulLateEndSeconds`. **`debug-intro-match`:** **Naruto S2E22** pares comparten fin **~85.7 s** vs selección **87.8 s** / IS **82.7 s**; recorte por cluster corto de candidatos + `peerMinEnd` con umbral de análisis **3 s** (`IntroConsensusEndTrimOvershootSeconds`). **Super S S1E3/E16/E17:** intro publicada **~111 s** con inicio **~19 s** (IS inicio **~12 s**, fin **~106 s**); mediana de duración en pass1 alineada al mismo inicio sigue **~92 s** (cola fingerprint compartida), cap a `start+mediana` no alcanza IS sin acoplar al inicio de temporada.

**Reglas:** `IntroPeerEndTrimMinGapSeconds` (**5 s**, documentado, sustituye `ReferenceScoring.HarmfulLateEndSeconds` en `TrimIntroOvershoots` / cold-open); cap de fin en `TrimIntroEndByFingerprintPeerSupport` cuando `fin > start + mediana(duración)` de **≥3** pass1 con `|Δstart|≤6` y soporte fingerprint en el offset del cap; mediana alineada vía `TryMedianSameStartPeerIntroDuration`. **Gate:** harmful **11→10**, `VS_BEST: NO_SERIES_WORSE`, skipped **0** (cae **Naruto S2E22**; Super S intros siguen harmful).

**Pendiente (r15 tareas 1–3):** Shippuden **S22E23/E26** créditos (preview-black, r6/r12); FP intro **Shippuden S1E32** / **OP S28E12** (r11); resto harmful sin cambio en esta pasada.

### Iter r16 (2026-12-09)

**Tarea A:** Constantes de análisis `CreditsAnalysisConstants.CorroboratedCreditsMaxEarlyStartLeadSeconds` / `CorroboratedCreditsMaxLateEndGapSeconds` (**5 s** cada una) sustituyen `ReferenceScoring.Harmful*` en `BlackFrameOnlyCreditsFilter`, `CreditsSegmentMerge`, `OutroEndPolicy`, `SeasonDetectionEngine`. Gate TOTAL+HARMFUL idénticos a **057a086**. **Commit `612135c`.**

**Tarea B (Shippuden S22E23/E26):** `debug-credits` E23 → negro **1034.51–1205.01**, preview capítulo **1174.965**, IS créditos **1150.7–1173.8**. Caída por `BlackFrameOnlyCreditsFilter` (rollo **>70 s** con inicio **>100 s** antes del preview tras cap en preview). E26: IS **1066–1088**, negro **1106+**; duración cap **~69 s** **<75 s** sin chromaprint pass1 fuerte. S22 en bench actual **0/42** outros publicados; pass1 temporada casi sin pares chromaprint con fin ≤**5 s** del preview (**<3** para mediana de cola tipo **~23 s**, r6/r8). Sin prototipo nuevo en ventana — riesgo S14E11 si se relaja sin precálculo de pares.

**Tarea C (S1E32 / OP S28E12):** Falsos positivos de intro tempranos vs OP real (r9/r11). Consenso robusto de inicio o “delayed intro” solo aislado ya regresó recall masivo (**Shippuden/OP** intros) en r11; sin diff de código.

**Tarea D (harmful restantes):** Super S S1E3/E16/E17 — inicio publicado **~19 s** vs IS **~12 s**, fin **~111 s** vs **~106 s** (r15: mediana duración pass1 no acopla inicio temporada). Arcane S1E3 fin recortado; INVENCIBLE S1E7 cold-open; S13E6 combined **736–792** vs IS **755–818**; S2E36 fin largo; Super S S1E1 chromaprint **1325** vs IS **1332** — sin cambio en esta pasada.