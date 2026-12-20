<p align="center">
  <img src="docs/brand/logo.png" alt="Booth: sing it, Booth builds the band" width="560">
</p>

<p align="center">
  <b>A simple studio for singers, on Mac and Windows.</b><br>
  Sing your idea. Booth writes the chords, drums, bass and keys around it, mixes your voice, and hands you a finished track.
</p>

<p align="center">
  <b>Works today with 2 DAWs on 2 platforms:</b> Ardour and FL Studio, on macOS and Windows.<br>
  More DAWs and platforms are planned (see <a href="#where-booth-runs">Where Booth runs</a>).
</p>

<p align="center">
  <img src="docs/screenshots/studio.png" alt="Booth studio screen" width="900">
</p>

---

## Where Booth runs

Booth doesn't replace your DAW. It drives a real one behind friendly screens, so every song stays an ordinary project you can open and keep working on.

| | macOS | Windows |
|---|---|---|
| **Ardour** | ✅ Mac app ([Ardour fork](https://github.com/umair13adil/ardour) over MCP) | ✅ Windows app, Ardour engine over MCP (less tested) |
| **FL Studio** | planned | ✅ Windows app, writes and renders `.flp` projects ([details](windows/README.md)) |

**Coming next:** more DAWs (Reaper first, then Ableton Live and Bitwig), FL Studio on the Mac, and Linux. Booth talks to each DAW through one engine interface, so adding a DAW doesn't change the app.

## What it does

Booth is for people who can sing but don't want to learn a DAW. You describe the feel in your own words, sing to a click and guide chords, and Booth's band plays around your take. Under the hood a full, professional DAW (an [Ardour](https://ardour.org) fork) does the real audio work, hidden behind five friendly screens.

| | |
|---|---|
| **1. Describe the song** | Name it (or leave the name empty and Booth names it), say the vibe ("mellow lo-fi for a rainy night"), pick a genre, key and tempo. |
| **2. Sing** | Booth sets up a session with section markers, a click and guide chords, then records your takes and shows your pitch against the key. |
| **3. Build my band** | One tap writes bass, drums and keys that follow the song form (intro, verse, chorus, verse 2, chorus 2, outro) and mixes your vocal. |
| **4. Shape it** | One-tap changes like *More upbeat*, *Chorus lift*, *Add strings* or *Warmer*, or just ask Booth in plain words. Every change is a new version you can compare and undo. |
| **5. Master & export** | A glue compressor on the master bus, normalized to −1 dB, exported as WAV and M4A. |

### Or start from a song sheet

Ask Gemini, ChatGPT or Claude for a song sheet (key, tempo, rhythm feel, and sections with one chord per bar and where each lyric line goes), then pick **From a song sheet** and paste it. Booth shows what it read before it builds anything: the key, the tempo choices, the drum groove and every section with its chords. It understands sheets like this:

```
Key: D Minor (Aeolian)
Tempo: 84 BPM (Chill Lo-Fi) or 92 BPM (Mid-Tempo Indie Groove)
Rhythm Feel: Kick on Beat 1 & the "and" of Beat 3; Snare/Rimshot on Beats 2 & 4; ghost notes on 16ths.
[Intro — 8 Bars]
| Dm | Bb | Gm | A7 | (x2)
Instrumentation: Soft electric piano. Bring in bass on bar 5.
[Hook — 8 Bars]
| Dm | Dm | Bb | Bb |
Line 1 ("Dil-e-nadaan..." — start singing on Beat 1)
```

The band follows the sheet's cues: the kick and snare pattern, ghost notes, bass coming in on a given bar, hats stripped back for the first bars of a verse, the band dropping out under a held note, and a sustained last chord. Then a **sound check** (mic level, headphones, your first note) takes you straight into recording, with the lyric line to sing now and the next one shown bar by bar.

### Or sing it your way first

Already hear the song in your head? Pick **Sing it raw**, **Use a vocal I have** or **Sing over a song**. You record (or bring in) an unmastered vocal with no click and no chords, and Booth takes it from there one step at a time. In each step one of Booth's five roles offers a few options. Every option has a **Preview** that renders your own song with that choice applied, and you **keep** it or **skip** the step. The checklist on the right shows what the finished track still needs.

| Step | Booth's role | What it does |
|---|---|---|
| Clean up the take | Audio specialist | Keep it raw, even out the level, or also filter out rumble below 90 Hz. |
| Your vocal sound | Mix engineer | Six vocal sounds (or none), heard on your own take. |
| Find the tempo | Music producer | Listens to your phrasing (or the backing track), offers the likely tempos, sets the song's tempo and slides your take onto the beat. |
| Chords for your melody | Music composer | Detects the key and picks chords bar by bar from the notes you sang: *Follows your melody*, *Simple and open*, *Richer, with 7ths*, or the second most likely key. |
| Build the band | Music producer | Just keys, a band in any of the five genres, or a full band with strings. |
| Balance the mix | Mix engineer | Vocal up front, balanced, or tucked in. |
| Master the track | Master engineer | Gentle polish, loud and punchy, or soft and warm, then WAV and M4A export. |

Skipping the tempo keeps the song free-time and vocal-only, so a raw a cappella take can be finished too.

### Song names

You never have to name a song before you start. Leave **Song name** empty and Booth picks one, then improves it while it still owns the name:

| How you start | Booth's name |
|---|---|
| **Use a vocal I have** | The vocal file's name, tidied: `dil_e_nadaan-vocal_take3_FINAL.m4a` becomes **Dil e Nadaan**. Recording words (vocal, vox, take 3, final, dry, acapella, v2, dates) are dropped. A file with no song in its name, like a phone's `New Recording 12.m4a`, keeps **New vocal**. |
| **Sing over a song** | The backing track's name: `midnight_rain_instrumental.mp3` becomes **Midnight Rain (my version)**. |
| **Record my voice** | From the vibe ("lo-fi for a rainy night" becomes **Rainy Night**), or the genre and key (**Lo-fi in A minor**). |
| **Sing it raw** | **Voice sketch**, then **Voice sketch in D minor** once Booth hears your key. |
| **From a song sheet** | The sheet's title, or its first lyric line. |
| **Jam live** | **Jam in** the key Booth found, e.g. **Jam in E minor**. |

Two songs never share a name: Booth adds 2, 3 and so on.

**Rename a song any time.** Click its name at the top of any song screen (the pencil), or right-click it in **Your songs** and pick **Rename…**. A name you give is yours: Booth never changes it again. Renaming changes only the name Booth shows and exports with; the song's folder in `~/Music/Booth` and its Ardour session (or FL Studio project) keep the name they were made with, so nothing that points at them breaks.

When you outgrow it, **Open in Ardour** (or **Open in FL Studio** on Windows) shows the exact same project in the full DAW. Nothing is locked in.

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
  <tr>
    <td><img src="docs/screenshots/start-modes.png" alt="Four ways to start"><br><b>Four ways to start.</b> Sing to Booth's chords, or sing raw, over a song, or from a vocal you have.</td>
    <td><img src="docs/screenshots/guide-cleanup.png" alt="Clean up the take"><br><b>Audio specialist.</b> Booth reports what it heard and offers clean-up options, each with a preview.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/guide-tempo.png" alt="Find the tempo"><br><b>Music producer.</b> Tempos found in your phrasing, previewed with a click.</td>
    <td><img src="docs/screenshots/guide-chords.png" alt="Chords for your melody"><br><b>Music composer.</b> Chords picked bar by bar from the notes you sang.</td>
  </tr>
</table>

All screenshots are of the real app driving a real Ardour engine.

## How it works

```
 Booth (SwiftUI)  ──►  Ask Booth (AI agent with tool use; Claude on the Mac)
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
* **Vocal analyzer** (Swift + Accelerate) reads a take and finds where the singing is, the tempo and beat grid (onset autocorrelation, refined by fitting the grid), the key (Krumhansl key profiles over the sung pitch) and per-bar chords (a Viterbi pass that scores how well each chord matches the notes sung in each bar).
* **Versions** are Ardour snapshots plus a rendered preview, so *Compare with v2* plays real audio and *Undo* restores the previous arrangement.

## Windows and FL Studio

Booth also runs on Windows, with the same screens, the same guided *sing it your way* flow and the same look as the Mac app. There it drives **FL Studio** (or Ardour). See [windows/README.md](windows/README.md) for how it works and exactly what FL Studio can and can't do from Booth.

<p align="center"><img src="docs/screenshots/windows-studio.png" alt="Booth for Windows, Studio screen" width="900"></p>

## Ask Booth: which AI it uses

Ask Booth is the "tell Booth what to change" box. It needs an API key from an AI provider; everything else in Booth works without one.

| Provider | Mac app | Windows app |
|---|---|---|
| Anthropic Claude | ✅ (the default, and what Booth is tested with) | ✅ (default) |
| OpenAI | planned | ✅ |
| Google Gemini | planned | ✅ (through Gemini's OpenAI-compatible endpoint) |
| OpenRouter, Groq, Mistral, DeepSeek, xAI | planned | ✅ |
| Ollama (local models, no key) and any other OpenAI-compatible server | planned | ✅ |

Ask Booth works by calling Booth's own tools (change the drums, set a level, change the vocal sound...), so the model you pick **must support tool (function) calling**. Bigger models follow the song and your words better; small local models may ignore tools or make odd changes. On Windows, pick the provider, key and model in **Settings**; keys are encrypted with Windows DPAPI. The Mac app is **Claude only for now**; other providers there are planned.

## Requirements

* macOS 14 or later, Xcode 16+ (Swift 6 toolchain)
* An Ardour build that includes the MCP HTTP control surface (the fork this project uses), including the `track_import_audio`, `session_set_tempo` and `region_remove` tools from [umair13adil/ardour#2](https://github.com/umair13adil/ardour/pull/2), at `~/Documents/Apps/ardour` by default. Change the folder in **Booth → Settings**.
* For Ask Booth on the Mac: a Claude API key, entered in **Booth → Settings** (stored in your Keychain) or set as `ANTHROPIC_API_KEY`. The Mac app only supports Claude for now. Everything else works without it.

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

## Limits

* Pitch correction needs the free x42 Autotune plugin; Booth shows pitch but doesn't correct it yet.
* The tempo finder assumes a steady tempo and 4/4. Rubato singing gets the closest steady tempo, or you skip the step and keep it free-time.
* Chords are diatonic to the detected key (no borrowed or secondary chords yet).
* Previews render about 20 seconds around where your singing starts; the final export renders the whole song.

## License

MIT, see [LICENSE](LICENSE). Ardour itself is GPL-2.0 and runs as a separate program.
