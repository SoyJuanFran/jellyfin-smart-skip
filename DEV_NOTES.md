# Smart Skip — developer notes

## Web script injection

Uses `IStartupFilter` middleware (`ClientScriptInjectionStartupFilter`), same pattern as Jellyfin Enhanced:
buffers `/web`, `/web/`, and `/web/index.html` GET responses, strips compression/range headers,
injects `<script plugin="Smart Skip" … src="../SmartSkip/client.js">` before `</body>` (idempotent;
skips if `/SmartSkip/client.js` is already present). Can be disabled with
`DisableScriptInjectionMiddleware` in plugin configuration.

## REST API (`/SmartSkip`)

| Method | Path | Auth |
|--------|------|------|
| GET | `client.js` | Anonymous |
| GET | `ClientConfig` | User |
| GET | `Segments/{itemId}` | User |
| GET | `Series/{seriesId}/Segments` | Admin |
| POST | `Analyze?seriesId&seasonId&force` | Admin (202) |
| GET | `Status` | User |

Segment refresh after analysis: `IMediaSegmentManager.RunSegmentPluginProviders` when
`PublishMediaSegments` is true. Provider name: **Smart Skip**.

## Web client item / position

- Item id: `ApiClient.getCurrentItemId()`, else hash query `id=`.
- Position: primary `<video>` `currentTime`; seek via `MediaController.currentPlayer.seek` or
  direct `video.currentTime`; next episode via `playbackManager.nextTrack` or OSD next button.
- Segments: merged Jellyfin `MediaSegments/{itemId}` (Intro/Outro) and `SmartSkip/Segments/{itemId}`.

## Limitations

- Season consensus is pairwise chromaprint (simplified vs Intro Skipper).
- No keyframe/silence snapping on intro end (kept simple).
- Runtime depends on Jellyfin `RunTimeTicks`; missing runtime skips some logic.
- Movie credits only when `DetectCreditsInMovies` is enabled (black-frame only).