<p align="center">
  <img src="docs/brand/logo.png" alt="Booth: sing it, Booth builds the band" width="560">
</p>

<p align="center">
  <b>A simple Mac studio for singers.</b><br>
  Sing your idea. Booth writes the chords, drums, bass and keys around it, mixes your voice, and hands you a finished track.
</p>

<p align="center">
  <img src="docs/screenshots/studio.png" alt="Booth studio screen" width="900">
</p>

---

## What it does

Booth is for people who can sing but don't want to learn a DAW. You describe the feel in your own words, sing to a click and guide chords, and Booth's band plays around your take. Under the hood a full, professional DAW (an [Ardour](https://ardour.org) fork) does the real audio work, hidden behind five friendly screens.

| | |
|---|---|
| **1. Describe the song** | Name it, say the vibe ("mellow lo-fi for a rainy night"), pick a genre, key and tempo. |
| **2. Sing** | Booth sets up a session with section markers, a click and guide chords, then records your takes and shows your pitch against the key. |
| **3. Build my band** | One tap writes bass, drums and keys that follow the song form (intro, verse, chorus, verse 2, chorus 2, outro) and mixes your vocal. |
| **4. Shape it** | One-tap changes like *More upbeat*, *Chorus lift*, *Add strings* or *Warmer*, or just ask Booth in plain words. Every change is a new version you can compare and undo. |
| **5. Master & export** | A glue compressor on the master bus, normalized to −1 dB, exported as WAV and M4A. |

When you outgrow it, **Open in Ardour** shows the exact same session in the full DAW. Nothing is locked in.

## Screens

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/start.png" alt="Start screen"><br><b>Start.</b> Name the song, describe the vibe, pick genre, key and tempo.</td>
    <td width="50%"><img src="docs/screenshots/record.png" alt="Record screen"><br><b>Record.</b> Bar counter, song sections, live pitch lane, lyrics and takes.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/drums.png" alt="Drum sound picker"><br><b>Drum sound.</b> Four kits from Booth's built-in drum instrument, plus pattern, swing, feel and fills.</td>
    <td><img src="docs/screenshots/vocal.png" alt="Vocal sound"><br><b>Your vocal sound.</b> Presets and a four-stage chain (tone, smoothness, echo, space) in singer words.</td>
  </tr>
</table>

All screenshots are of the real app driving a real Ardour engine.

## How it works

```
 Booth (SwiftUI)  ──►  Ask Booth (Claude agent, tool use)
        │                        │
        └────────────┬───────────┘
                     ▼
      Ardour MCP server  (http://127.0.0.1:4820/mcp)
                     │
                     ▼
      Ardour, running hidden as the audio engine
```

* **Booth app** is a native SwiftUI Mac app (Swift package, macOS 14+). It turns singer-level intents ("lift the chorus") into exact Ardour operations: tracks, plugins, MIDI parts, mutes, levels, snapshots and exports.
* **Arranger** generates the parts in Swift: chord progressions per genre and section, bass lines, drum grooves with humanized timing, keys voicings and a string pad.
* **Booth Drums** is a small synthesized drum instrument written as an Ardour Lua DSP script (kick, snare, clap, hats, toms, crash, ride, with four kits). Booth installs it into Ardour's scripts folder.
* **Ask Booth** is a Claude agent with Booth's own tools (`booth_change`, `booth_set_level`, `booth_set_vocal_sound`, `booth_set_drums`) plus Ardour's MCP tools. It answers like a session musician: "I made the drums lighter in the verse."
* **Versions** are Ardour snapshots plus a rendered preview, so *Compare with v2* plays real audio and *Undo* restores the previous arrangement.

## Requirements

* macOS 14 or later, Xcode 16+ (Swift 6 toolchain)
* An Ardour build that includes the MCP HTTP control surface (the fork this project uses), at `~/Documents/Apps/ardour` by default. Change the folder in **Booth → Settings**.
* For Ask Booth: a Claude API key, entered in **Booth → Settings** (stored in your Keychain) or set as `ANTHROPIC_API_KEY`. Everything else works without it.

## Build and run

```bash
swift build
swift test
```

Make a proper app bundle (with icon and microphone permission):

```bash
./scripts/build-app.sh
```

```bash
open build/Booth.app
```

Songs live in `~/Music/Booth/<song>/`, each one a normal Ardour session plus a `booth.json` with the arrangement and version history.

### Options

| Launch flag | What it does |
|---|---|
| `-mcpPort 4821` | Talk to (and launch) Ardour on another port, e.g. to run Booth beside your own Ardour. |
| `-libraryRoot <folder>` | Keep songs somewhere other than `~/Music/Booth`. |
| `-ardourHome <folder>` | Give the engine its own Ardour preferences folder. |
| `-showArdour YES` | Don't hide the engine's window. |

## Limits in v0.1

* *Sing over a song* and *Use a vocal I have* need audio import, which Ardour's MCP server doesn't offer yet.
* Tempo is set when a song is created (patched into the session file); there is no MCP tool to change it later.
* Pitch correction needs the free x42 Autotune plugin; Booth shows pitch but doesn't correct it yet.
* The key isn't detected from your voice; you pick it on the start screen.

## License

MIT, see [LICENSE](LICENSE). Ardour itself is GPL-2.0 and runs as a separate program.
