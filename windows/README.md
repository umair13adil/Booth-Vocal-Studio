# Booth for Windows

The Windows variant of Booth: the same singer-first app, with the same screens and look as the Mac app, driving
**FL Studio** (or Ardour). Booth works today with 2 DAWs (Ardour and FL Studio) on 2 platforms (macOS and Windows);
more DAWs are planned.
.NET 8, [Avalonia](https://avaloniaui.net) for the UI, NAudio for the microphone and playback.

Everything from the Mac app is here: the four ways to start (record to Booth's chords, sing it raw, sing over a song,
use a vocal you have), the guided eight-step flow with Booth's five roles, a Preview on every option and the
checklist of what the track needs; the Record screen with bar counter, song sections, live pitch lane, lyrics and
takes; the Studio with versions, compare, the lane timeline, one-tap changes, Ask Booth and mastering; and the drum,
instrument and vocal-sound pickers.

```
windows/
  src/Booth.Core      music, song model, engines (FL Studio, Ardour), vocal analyzer, guided flow,
                      vocal chain, mastering, Ask Booth (Claude, OpenAI, Gemini, any OpenAI-compatible API)
  src/Booth.App       the app (Start, Record, Guide, Studio; sound, vocal and settings sheets)
  tests/              arranger, .flp writer, FL Studio engine, guided flow, analyzer and audio tests
```

## Build

```powershell
winget install Microsoft.DotNet.SDK.8
cd windows
.\build.ps1            # tests, then publish\Booth.exe (self-contained, no install needed)
```

`dotnet run --project src/Booth.App` runs it from source. The core and its tests also build and run on macOS and Linux.

## How Booth drives FL Studio

FL Studio's Python API only runs inside FL as MIDI-controller or piano-roll scripts. It can't add instruments,
import audio, place playlist clips or render, and the community FL Studio MCP servers inherit those limits. So Booth
goes around the open app:

1. **Booth writes the `.flp` itself.** It starts from one of FL Studio's own templates for the genre
   (Chillout for lo-fi, HipHop-Trap for R&B, ...), clears it, and writes one pattern per part (keys, bass, drums,
   pad) plus playlist clips across the whole song. Instruments come from the template's own channels; when a template
   lacks one, Booth copies that channel (plugin and settings) from another stock template. Drum kits come from an FPC
   (General MIDI notes) or from single-hit Samplers.
2. **Booth records and shapes your vocal.** It records the mic itself, runs its vocal chain (tone EQ, compressor,
   tempo-synced echo, reverb: the same four macros as the Mac app) and puts the result in the project as a Sampler
   channel on playlist track 1.
3. **FL Studio renders it headless:** `FL64.exe /R /Ewav song.flp`. Booth plays the result as the version preview,
   and *Master & export* masters the render in Booth (glue compression, tone, peaks at -1 dB).
4. **Open in FL Studio** opens the same project with every channel, pattern and clip editable.

The project writer is a C# port of the format work in
[Project5pi MIDI for Claude](https://github.com/ProjectFlowmar/project5pi-midi-for-claude) (MIT), which documents the
`.flp` event layout up to FL Studio 2026.

### What works with FL Studio, and what doesn't

| | FL Studio | Ardour (Mac app) |
|---|---|---|
| Build the band (keys, bass, drums, strings) from FL's stock instruments | yes | yes |
| One-tap changes, versions, compare and go back | yes (each version is a saved `.flp` + preview) | yes |
| Your vocal in the song | yes, recorded by Booth, placed as a Sampler clip | yes |
| Vocal sound (tone, smooth, echo, space) | yes, processed in Booth before FL | ACE plugins in Ardour |
| Lane levels and mutes | yes (levels move note velocity relative to the template's mix) | faders |
| Drum kits | from FL templates' FPC or samplers | Booth Drums |
| Render and master | yes, FL renders; Booth masters | yes |
| Load a specific third-party plugin by name | no (FL can't load plugins from outside) | yes |
| Move FL's mixer faders or add mixer effects | no, not from a project file yet | yes |
| Live record and transport inside FL | no; FL must be **closed** while Booth renders | yes |
| Ask Booth | Booth's own tools; Claude, OpenAI, Gemini and more | Booth's tools plus Ardour's MCP tools; Claude only |
| Guided flow previews | clean-up, sound and tempo instant; chords, band, mix and master render only the preview's bars in FL, and a preview you've heard before plays at once. The whole song renders once, when you finish | rendered by Ardour |
| Redo any guided step | yes: click a step in the checklist (or **Redo a step** in the studio) | not yet |
| Delete a song | yes, after you confirm (right-click or the bin icon in Your songs) | not yet |

Pin your own instruments in `%APPDATA%\Booth\fl-kit.json`, e.g.
`{ "base": "My Template", "keys": "My Template/Rhodes", "drums": "Trap" }`.

### Checking against a real FL Studio

`tools\Booth.FlProbe` runs Booth's FL engine against the FL Studio on this PC (close FL Studio first):

```powershell
dotnet run --project tools\Booth.FlProbe -- templates
dotnet run --project tools\Booth.FlProbe -- e2e C:\temp\booth-e2e Lofi Rnb Ballad
```

`templates` lists every FL template with its FL version, PPQ, playlist item size and channels.
`e2e` builds an 8-bar song per genre with a test-tone vocal, renders it with `FL64 /R`, then renders
each part alone and prints the length and RMS level for each bar, so a silent or missing part shows up.
Last checked with FL Studio 2024 (24.1.1.4285): all five genres render, and every part plays.
## Ask Booth with any AI provider

Pick the provider in **Settings** (gear at the bottom of the song list), paste its API key and choose a model
(**Load models** lists what your key can use). Keys are stored per provider, encrypted with Windows DPAPI, and are
only sent to that provider. Booth also reads the usual environment variables (`ANTHROPIC_API_KEY`, `OPENAI_API_KEY`,
`GEMINI_API_KEY`, `OPENROUTER_API_KEY`, ...).

| Provider | How Booth talks to it | Default model |
|---|---|---|
| Anthropic Claude | Anthropic SDK, with automatic fallback if a request is declined | `claude-opus-5-5` |
| OpenAI | Chat Completions with tool calling | `gpt-6.3-astra` |
| Google Gemini | Gemini's OpenAI-compatible endpoint | `gemini-3.8-flash` |
| OpenRouter, Groq, Mistral, DeepSeek, xAI | their OpenAI-compatible endpoints | pick one |
| Ollama | `http://localhost:11434/v1`, no key | pick one |
| Custom | any OpenAI-compatible base URL | pick one |

The model must support tool (function) calling, because Ask Booth changes the song through Booth's tools.
Claude is what Booth is built and tested with; other strong tool-calling models work too, small local models less
reliably.

## Song names

Same as the Mac: leave the name empty and Booth names the song from the vocal file you bring in
(`dil_e_nadaan-vocal_take3_FINAL.m4a` → **Dil e Nadaan**), the backing track (**Midnight Rain (my version)**), the
vibe, the key it hears, the sheet or the jam. Click the name at the top of any song screen, or right-click a song in
**Your songs** → **Rename…**, to rename it any time. Only the name changes: the song folder and the FL Studio
project keep theirs. The rules live in `Booth.Core/Model/SongNamer.cs` (port of `SongNamer.swift`; the tests check
the same names on both).

## Settings

`%APPDATA%\Booth\settings.json`: engine (`flstudio` or `ardour`), FL64.exe path (found in Program Files when empty),
extra template folders, Ardour MCP port, songs folder (`Music\Booth` by default), previews on/off, the Ask Booth
provider, model and (DPAPI-encrypted) keys.

## Help me write: words for a hummed tune

"Help me write" is next to the lyrics on Record and in the first guided step.

1. **Your tune.** Pick the part, hum it on "da da da" with a breath between lines, or use the take you have. `HumReader`
   finds the lines, the syllables in each and the held notes from the sound alone, on this PC. If the band is ready it plays
   along from one bar before the part. Closed-mouth humming ("mmm") hides repeated notes, so its counts can be low; − and +
   correct a line.
2. **What it's about.** A few words, and English, Urdu or Hindi (Roman letters).
3. **Your words.** The AI from Settings (this computer or cloud) writes three ideas. It gets the number of syllables per
   line, the held ones, your description, the mood and the song's other lyrics, never the recording. Booth counts every line
   itself (`Syllables`) and sends lines that are off by more than one back to be reworded. Edit any word, ask for another
   wording of one line, or type everything yourself without AI: the count follows.

"Put in my lyrics" writes them under the part's heading, and asks before replacing words. In a song made from a song sheet
the lines shown while recording change too. Cloud use counts in the monthly budget like Ask Booth.

![Help me write](../docs/screenshots/windows-lyrics.png)

(The words in this picture are sample text, not a real model's answer.)

## Your lyrics: a list of their own

The first screen has two lists, **Songs** and **Lyrics**. Lyrics are saved apart from songs, so the same words can be sung
in as many songs and takes as you like.

- **Write or bring in.** "Write lyrics" opens a page that saves as you type. "Add the words of … songs" copies in what your
  songs already have; songs with the same words share one entry. In a song, "Save to my lyrics" does it for that one.
- **Use them.** Pick lyrics in the new song form, press "Start a song with these" in the lyrics page, or "My lyrics…" under
  a song's words (Record and the first guided step).
- **Editing.** Every song has its own copy, so changing or deleting saved lyrics never changes a song. The lyrics page lists
  the songs that use them, and "Use these words" updates one. In the song, "Update saved" and "Use saved" go either way.
  Booth asks before it replaces words that are kept nowhere else.
- **Takes** remember the words they were sung to: a take sung to different words says so, and its tooltip shows them.

Each entry is a JSON file in `Music\Booth\.lyrics` (`Booth.Core/Model/LyricBook.cs`); fields from a newer Booth are kept.

![Your lyrics](../docs/screenshots/windows-my-lyrics.png)

## Vocal booth sheet: words that move with the beat

"Booth sheet" is next to the lyrics on Record and in the first guided step.

1. **Your lyrics.** Type them, paste them, open a text file or pick saved ones. A finished booth sheet can be pasted too.
2. **The marks.** The AI from Settings adds breaths (`/` quick, `//` full), held notes (`[—]`), loud words (CAPITALS), soft
   words (*italics*) and a cue per part. It gets the lyrics, the song's name, tempo, key and style, never a recording. Booth
   compares every line word by word (`SheetWriter`), asks once more when words changed, and else marks the line itself.
   "Quick marks, no AI" uses only Booth's rules. Tone, hold, breath and cues can be changed per line.
3. **The booth.** Full screen. The line to sing is big and lights up word by word, with beat dots, a count-in and a map of
   the song. Keys: R record, Space play, Esc back, + and − text size.
4. **The take log.** Booth fills in which take covered which part. After a take, mark lines good or redo in the booth. "Save
   as Markdown" writes header, legend, cue sheet and log into the song's folder.

**Timing.** `SheetTimeline` puts the parts on the song's bars and shares the bars out over the lines by syllables, breaths and
held notes. That is an estimate. "Tap the lines" plays the song once and takes each line's start from the space bar; a tempo
change moves the taps along. The screen follows the sound as it is heard (`HeardClock`), not where Booth reads the file. A
song sung raw has no band or backing track to move with, so there the sheet can be made but not played.

A vocal sheet pasted under "From a song sheet" starts a song with the same parts, with a click and guide chords.

![The booth](../docs/screenshots/windows-booth-screen.png)

![The sheet](../docs/screenshots/windows-booth-sheet.png)

(Sample lyrics, marked by Booth's own rules.)

## Screens

<table>
  <tr>
    <td width="50%"><img src="../docs/screenshots/windows-start.png" alt="Start"><br><b>Start.</b> Name, vibe, genre, key and tempo.</td>
    <td width="50%"><img src="../docs/screenshots/windows-start-modes.png" alt="Four ways to start"><br><b>Four ways to start.</b></td>
  </tr>
  <tr>
    <td><img src="../docs/screenshots/windows-record.png" alt="Record"><br><b>Record.</b> Bar counter, sections, live pitch, lyrics and takes.</td>
    <td><img src="../docs/screenshots/windows-guide.png" alt="Guide"><br><b>Guided flow.</b> Chords picked from the notes you sang.</td>
  </tr>
  <tr>
    <td><img src="../docs/screenshots/windows-studio.png" alt="Studio"><br><b>Studio.</b> Versions, lanes, one-tap changes, Ask Booth.</td>
    <td><img src="../docs/screenshots/windows-vocal.png" alt="Vocal sound"><br><b>Your vocal sound.</b></td>
  </tr>
  <tr>
    <td><img src="../docs/screenshots/windows-drums.png" alt="Drum sound"><br><b>Drum sound.</b> FL Studio kits, pattern, swing, feel, fills.</td>
    <td><img src="../docs/screenshots/windows-settings.png" alt="Settings"><br><b>Settings.</b> Engine and Ask Booth provider.</td>
  </tr>
</table>

(Rendered headless on Linux with sample songs, with FL Studio absent, hence "FL Studio not found".)
