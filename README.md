# Smart Skip

Jellyfin server plugin (12.4.x) that detects TV intros and end credits (chromaprint via bundled
`jellyfin-ffmpeg`, chapter markers, black-frame roll detection, and combined chromaprint/black-frame
refinement), plus optional **Preview** / **Recap** from chapters. Publishes `Intro`/`Outro`
[media segments](https://jellyfin.org/docs/general/server/media-segments), and adds a configurable
keyboard skip in the web client.

## What it does

- Analyzes each season by comparing audio fingerprints across episodes to find shared intros and credits,
  with chapter-based segments when markers are present, analysis-versioned storage (re-scan after upgrades), and preview-aware outro end times.
- Stores results per episode and can publish them as Jellyfin media segments for apps that support skip buttons.
- Injects a small web script so you can press a key to skip only while playback is inside a detected segment.

## Install

1. Add this repository URL to **Dashboard → Plugins → Repositories** (placeholder: `https://example.com/smart-skip/manifest.json`).
2. Install **Smart Skip** from the catalog and restart Jellyfin.

## Settings

Open **Dashboard → Plugins → Smart Skip**:

- **Skip controls** (top): **Skip key** (default `S`; Space, Enter, and arrow keys work), **Enable intro skip**, **Enable credits/outro skip** (off disables key and auto-skip for that type), **Show on-screen skip button**, plus **auto-skip** toggles (auto-skip off by default).
- Detection, **Publish Smart Skip segments to Jellyfin Media Segments (for other clients)**, libraries, and FFmpeg parallelism below.

## How skipping works

- The web client loads segments from **Smart Skip only** (`/SmartSkip/Segments`); it does not merge Jellyfin’s shared Media Segments API (so Intro Skipper segments are not used for web skip).
- The key and on-screen button work only when the playhead is inside a Smart Skip **Intro** or **Outro** segment; otherwise the event is left alone.
- **Intro** → seek to the end of the segment.
- **Outro** → if the segment reaches the last ~3 seconds of the episode, go to the **next episode**; otherwise seek to the end of the credits.
- Auto-skip uses the same rules once per segment per playback until you change the item or seek back into a segment after an auto-skip.

## Keyboard conflicts

[Jellyfin Enhanced](https://github.com/n00bjs/Jellyfin-Enhanced) binds **`S`** to the subtitle menu and **`O`** to its own intro/outro skip on `document` in capture phase. Smart Skip listens on **`window`** in capture phase and only calls `preventDefault` while you are inside a Smart Skip segment, so **`S` still opens the subtitle menu** outside segments. You can change the key in either plugin if you prefer.

## Using alongside Intro Skipper

If both plugins are installed, turn off **Publish Smart Skip segments to Jellyfin Media Segments** in one of them (or in Intro Skipper) to avoid duplicate `Intro`/`Outro` segments for other clients. Web playback skip still uses Smart Skip’s own segment store.

## Mobile and TV apps

The configurable key works in the **Jellyfin web client** only. Native apps (Findroid, Android TV, etc.) use published media segments when **Publish segments to Jellyfin** is enabled and show their own skip control when the app supports media segments.

## Credits

Detection logic is adapted from [Intro Skipper](https://github.com/intro-skipper/intro-skipper) (GPL-3.0-only). See `NOTICE`.

## Optional JS tests

If `node` is on your `PATH`:

```bash
node --test Jellyfin.Plugin.SmartSkip.Tests/js/client.helpers.test.js
```

On Windows (PowerShell or cmd), pass a glob because directory discovery differs from Unix:

```bash
node --test Jellyfin.Plugin.SmartSkip.Tests\js\*.test.js
```

## License

GPL-3.0-only.