# Smart Skip

Jellyfin server plugin (12.4.x) that detects TV intros and end credits from season audio
fingerprints (chromaprint via bundled `jellyfin-ffmpeg`), optionally publishes
`Intro`/`Outro` [media segments](https://jellyfin.org/docs/general/server/media-segments),
and adds a configurable keyboard skip in the web client.

## Skip key (default `S`)

The client script is injected into `/web/index.html` at request time (same middleware
pattern as [Jellyfin Enhanced](https://github.com/n00bjs/Jellyfin-Enhanced)): it only
handles the key when playback is inside an intro or outro segment, using capture phase
so other shortcuts normally still work.

| Key | Jellyfin web | Jellyfin Enhanced (typical) |
|-----|--------------|-----------------------------|
| `S` | Subtitle delay (when subtitles menu focused) | Not a global default |

Because Smart Skip ignores the key unless you are inside a segment (and skips inputs/dialogs),
collisions are rare.

## Configuration

Dashboard → Plugins → Smart Skip. Set libraries, detection toggles, parallelism, and the skip key.

## License

GPL-3.0-only. Detection logic is adapted from [Intro Skipper](https://github.com/intro-skipper/intro-skipper) (see `NOTICE`).