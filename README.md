<p align="center">
  <img src="docs/brand/logo.png" alt="Booth: sing it, Booth builds the band" width="560">
</p>

<h3 align="center">The studio that starts with your voice.</h3>

<p align="center">
  Sing an idea. Booth hears your key, your tempo and your melody, writes the band around you, mixes and masters it,<br>
  and hands you a real studio project with your voice in it. No DAW skills, no music theory, no prompt engineering.
</p>

<p align="center">
  <b>macOS</b> · <b>Windows</b> · drives <b>Ardour</b> and <b>FL Studio</b> · private AI that can run entirely on your computer<br>
  <b>New on Windows: Quick Vocal</b>, from a beat to a finished song with nothing else to install.
</p>

<p align="center">
  <a href="https://apps.microsoft.com/detail/9NDKR1RHMDLW"><picture>
    <source media="(prefers-color-scheme: dark)" srcset="https://get.microsoft.com/images/en-us%20light.svg">
    <img src="https://get.microsoft.com/images/en-us%20dark.svg" alt="Get Booth Vocal Studio from the Microsoft Store" width="200">
  </picture></a>
</p>

<p align="center">
  <b>Free on the Microsoft Store</b> as <b>Booth Vocal Studio</b>.<br>
  Coming soon to the <b>Mac App Store</b>. An <b>iPhone and iPad app</b> is planned.
</p>

<p align="center">
  <a href="#get-booth">Get Booth</a> · <a href="#two-ways-to-work">Quick Vocal or Studio</a> · <a href="#seven-ways-to-start">Ways to start</a> · <a href="#before-you-sing">Before you sing</a> ·
  <a href="#your-production-team">Production team</a> · <a href="#the-studio">Studio</a> ·
  <a href="#ask-booth-on-your-computer-or-in-the-cloud">Ask Booth</a> · <a href="#where-booth-runs-and-where-its-going">Mac and Windows</a> ·
  <a href="#screens">Screens</a> · <a href="#build-from-source">Build</a>
</p>

<p align="center">
  <img src="docs/screenshots/studio.png" alt="Booth studio screen" width="900">
</p>

---

## The idea

Millions of people can sing. Almost none of them can run a DAW. Today they have two choices: learn a professional
studio (months of tutorials about buses, plugins and quantize grids), or type a prompt into an AI song generator and
get back a song that isn't theirs, sung by a voice that isn't theirs, in a file they can't really change.

**Booth is the third choice.** Your voice is the input, and it stays the star. Booth puts a whole production team
behind you, an audio specialist, a composer, a producer, a mix engineer and a mastering engineer, and they work the
way a good session band does: they listen to you first, then play around you.

> **AI generators give you a file. Booth gives you a session with your voice in it.**

## What makes Booth different

| | |
|---|---|
| 🎤 **Your voice leads, the band follows** | Booth doesn't invent a song from a text prompt. It analyses what *you* sang (where the singing is, the tempo, the key, the notes in every bar) and builds chords, bass, drums and keys that fit your melody. |
| 🥁 **A band that jams with you, live** | Pick **Jam live**, put on headphones and just start singing. Booth finds your key from your pitch, picks a chord each bar from the notes you sing, builds up when you get louder, strips back when you get quiet and vamps when you stop. Keep the bars you love and they become a real song. |
| 🎛️ **A real DAW underneath, nothing locked in** | Every song is an ordinary [Ardour](https://ardour.org) session or **FL Studio** `.flp` project. **Open in Ardour** or **Open in FL Studio** shows the exact same project, every track and part editable, ready for you or a producer to take further. |
| 🧑‍🎤 **A production team, in singer words** | Five roles guide you one step at a time and talk like musicians, not manuals: "a bit warmer", "lift the chorus", "vocal up front". Every option has a **Preview** rendered with *your own take*, so you choose with your ears. |
| 🔒 **Private by design** | **Ask Booth** can run on a free AI model on your own computer. Booth reads your machine, recommends a model that fits, downloads and starts it for you, and shows a 🔒 line proving every ask stays on `127.0.0.1`. Prefer the cloud? Switch to Claude (and on Windows, OpenAI, Gemini and more) any time. |
| 📝 **From idea to song, any way it arrives** | Hum it, sing it raw, sing over a backing track, bring a vocal you already have, paste a song sheet from Gemini, ChatGPT or Claude, or jam it live. Seven ways in, one finished track out. |
| 🎯 **Shaped around you** 🪟 | Booth finds a key that suits your range, writes words that fit the tune you hummed, stacks harmonies made from your own voice, and remembers how you like to work. |
| 🕰️ **Fearless experimenting** | Every change is a new version with real audio. Compare v3 with v1, undo anything, and never lose the take you loved. |

🪟 marks what is on Windows only for now. Everything else is on both Mac and Windows.

## Get Booth

* **Windows:** install [Booth Vocal Studio from the Microsoft Store](https://apps.microsoft.com/detail/9NDKR1RHMDLW). It's free, and updates come through the
  Store. Quick Vocal needs nothing else; the Studio also needs FL Studio or Ardour.
* **Mac:** [build it from source](#build-from-source) for now. The Mac App Store version is on its way.

## Two ways to work

On Windows, Booth asks which one you want the first time, and you can switch on the start screen any time.

| | **Quick Vocal** 🪟 | **Studio** |
|---|---|---|
| **For** | Singing over a beat you have | A song built around your voice |
| **You need** | A microphone and headphones | FL Studio or Ardour as well |
| **Steps** | Beat, record, pick a sound, check the mix, save | Record or bring a vocal, guided steps with a production team, versions, Ask Booth |
| **Internet and AI** | None. Works offline. | None needed. Ask Booth can use an AI on your computer or in the cloud. |
| **You get** | A mastered WAV or MP3, or stems | A mastered song and an editable FL Studio or Ardour project |

<p align="center"><img src="docs/screenshots/windows-quick.png" alt="Quick Vocal: beat, take, vocal sound, mix check and saving on one screen" width="820"></p>

**Quick Vocal** is one screen. Drop in an MP3, WAV or M4A, and Booth hears its tempo and key. Sing, pick one of six sounds (Clean Pop,
Melodic Trap, Smooth R&B, Lo-fi Bedroom, Intimate Acoustic, Big Ballad) and move its sliders, clean up room noise, and hear the mix as it
would sound on a phone, in earbuds or in a car. Want more later? Open the same song in FL Studio or in Booth's studio
([details](windows/README.md#quick-vocal)).

The rest of this page is about the Studio.

## Seven ways to start

<p align="center"><img src="docs/screenshots/start-modes.png" alt="Ways to start a song in Booth" width="820"></p>

| Start with | What happens |
|---|---|
| **Record my voice** | Describe the vibe ("mellow lo-fi for a rainy night"), pick a genre, key and tempo. Booth sets up sections, a click and guide chords, then records your takes with a live pitch lane. **Build my band** writes the rest. |
| **Sing it raw** | No click, no chords. Just sing. Booth's team then finds the tempo and key in your take and builds the song around it, step by step. |
| **Sing over a song** | Bring a backing track and test your vocals against it. Booth lines everything up and mixes you in. |
| **Use a vocal I have** | Drop in a vocal you recorded anywhere, even on your phone. Booth cleans it up and produces it. |
| **Three ideas for my vocal** 🪟 | Bring or sing a vocal, pick a mood, style and genre or let Booth decide, and compare three different productions of it: the closest match, a different feel and a surprise. Keep one and it becomes your song. |
| **From a song sheet** | Paste a sheet with key, tempo, groove, sections and one chord per bar. Booth shows what it read, builds a band that follows every cue, runs a sound check and takes you straight into recording, with the lyric to sing now and the next one shown bar by bar. |
| **Jam live** | Sing freely and Booth's band follows you in real time. Tap **Hold**, **Build** or **Drop** to steer it, then **Keep this jam** to turn your best bars into a song. |

## Before you sing

Booth helps with the part most studios skip: getting the song ready for *your* voice. 🪟 All of this is on Windows only for now.

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/windows-fit.png" alt="Fit to my voice"><br><b>Fit to my voice.</b> Booth learns your range once, hears the tune, points out the notes that sit too high or low, and moves the band to a key you can sing.</td>
    <td width="50%"><img src="docs/screenshots/windows-lyrics.png" alt="Help me write"><br><b>Help me write.</b> Hum a tune on "da da da". Booth counts the syllables in every line and writes three ideas that fit, in English, or in Urdu or Hindi in Roman letters. The humming never leaves your PC. (Sample words.)</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/windows-booth-screen.png" alt="The vocal booth"><br><b>Vocal booth sheet.</b> Booth marks where to breathe, hold, push and sing softly. In the booth the words fill the screen and light up with the beat while you record, and a take log tracks which take has the good lines.</td>
    <td><img src="docs/screenshots/windows-my-lyrics.png" alt="Your lyrics"><br><b>Your lyrics.</b> Save words once and sing them in any song. Each song and take keeps the words it was sung with until you ask for the new ones.</td>
  </tr>
</table>

## Your production team

When you start from your own voice, Booth walks you through the song one step at a time. In each step one role offers
a few choices, you **Preview** each on your song, then **keep** it or **skip** it. A checklist shows what the
finished track still needs. On Windows you can click any step in that checklist to go back and redo it, in any order;
previews render only a few bars, and the whole song is rendered once, when you finish.

| Step | Role | What it does |
|---|---|---|
| Clean up the take | Audio specialist | Keep it raw, even out the level, or filter out rumble. |
| Your vocal sound | Mix engineer | Six vocal sounds, or shape it yourself: tone, smoothness, echo and space. |
| Find the tempo | Music producer | Listens to your phrasing, offers the likely tempos and slides your take onto the beat. Or keep it free-time. |
| Chords for your melody | Music composer | Detects your key and picks chords bar by bar from the notes you sang: *follows your melody*, *simple and open*, *richer with 7ths*. |
| Build the band | Music producer | Just keys, a band in one of 13 styles, or a full band with strings. |
| Balance the mix | Mix engineer | Vocal up front, balanced, or tucked in. |
| Master the track | Mastering engineer | Gentle polish, loud and punchy, or soft and warm, then WAV and M4A export. |

### Song styles

| | Styles |
|---|---|
| Chill and soul | Lo-fi, R&B, jazz 🪟 |
| Pop and band | Acoustic, pop ballad, rock 🪟, pop 🪟 |
| Hip-hop | Hip-hop 🪟, trap 🪟 |
| Dance and groove | Afrobeats, funk 🪟, house 🪟, reggaeton 🪟 |

🪟 Windows only for now.

## The Studio

Once there's a band, the Studio is where the song gets finished:

* **One-tap changes:** *More upbeat*, *Chorus lift*, *Add strings*, *Warmer*, and more. Each makes a new version.
* **Pick your sounds:** drum kits, patterns, swing and fills; instruments for every lane; a vocal effects chain with
  an *Advanced* drawer one click deeper when you want it.
* **Tuning and harmonies** 🪟**:** tune your take from *Natural*, which keeps your vibrato and slides, to *Tight*, and add
  doubles or harmonies above and below, all made from your own voice. No plugins, and your recording is never changed.
* **Ask Booth:** say what you want in plain words ("make the drums lighter in the verse") and Booth does it, then
  tells you what it changed like a session musician would.
* **A player built for singers:** play, loop a part, jump between verse and chorus, and a clickable map of the song.
* **Play live from FL Studio** 🪟**:** with the song open in FL Studio, Booth's player can drive FL itself, so you hear edits
  you just made there. Optional, with a [one-time setup](windows/README.md#play-live-from-an-open-fl-studio).
* **Master & export:** one tap to a finished, normalized WAV and M4A.

## Ask Booth: on your computer or in the cloud

| | On this computer (free, private) | Cloud |
|---|---|---|
| **Mac** | ✅ Ollama, LM Studio, llama.cpp, or a model Booth downloads for you | ✅ Anthropic Claude |
| **Windows** | ✅ the same | ✅ Claude, OpenAI, Gemini, OpenRouter, Groq, Mistral, DeepSeek, xAI, or any OpenAI-compatible server |

Booth finds local AI servers and model files already on your computer, reads your memory and chip, and recommends
models that will run well (Qwen3, Llama 3.2, Gemma 3), with one-click download and test. In local mode no ask ever
leaves your machine, and Booth checks that on every call. Everything else in Booth works with no AI account at all.

Ask Booth is careful with cloud spending too: simple asks are handled locally for free, there's a monthly token
budget, and Booth asks before anything expensive.

## Easy from the first minute

🪟 Windows only for now:

* **Setup assistant:** the first time Booth opens, it finds FL Studio, checks your mic and headphones, and helps you choose
  where Ask Booth's AI runs. A **mic button** on every recording screen shows which mic Booth hears and switches it.
* **Walkthroughs:** the first time you use a feature, a short animation shows how it works. Skip any of them, or turn them
  all off.
* **Booth remembers how you work:** your usual genre, tempo, key, mood, drums and vocal sound, learned from your past songs.
  New songs start that way, and recommendations lean towards what you keep. It's worked out on your computer without AI, and
  you can see it, switch it off or erase it ([details](windows/README.md#what-booth-remembers)).

## Where Booth runs, and where it's going

| | macOS | Windows |
|---|---|---|
| **Ardour** | ✅ Mac app, driving an [Ardour fork](https://github.com/umair13adil/ardour) over MCP | ✅ Ardour engine over MCP |
| **FL Studio** | planned | ✅ writes and renders real `.flp` projects ([details](windows/README.md)) |

| Feature | macOS | Windows |
|---|---|---|
| Quick Vocal: beat to finished song without a music program | not yet | ✅ |
| Record, sing raw, sing over a song, use a vocal, song sheet, jam live | ✅ | ✅ |
| Guided steps, Studio, versions, Ask Booth, mastering | ✅ | ✅ |
| Three ideas for a vocal | not yet | ✅ |
| Song styles | 5 | 13 |
| Fit to my voice, tuning and harmonies | not yet | ✅ |
| Help me write, your lyrics, vocal booth sheet | not yet | ✅ |
| Setup assistant, mic button, walkthroughs, Booth remembers | not yet | ✅ |
| Redo any guided step, delete songs | not yet | ✅ |

**Coming up**

* 🍎 **Mac App Store**: Booth is coming to the Mac App Store soon, for a one-click install.
* 📱 **iPhone and iPad**: a Booth app for iOS is planned, so you can catch an idea the moment you hear it.
* 🎚️ **More DAWs**: Reaper first, then Ableton Live and Bitwig. Booth talks to each DAW through one engine
  interface, so a new DAW doesn't change the app.
* The Windows-only features above on the Mac, FL Studio on the Mac, and Linux.

## Screens

<table>
  <tr>
    <td width="50%"><img src="docs/screenshots/start.png" alt="Start screen"><br><b>Start.</b> Describe the vibe, pick genre, key and tempo, or leave the name empty and Booth names the song for you.</td>
    <td width="50%"><img src="docs/screenshots/record.png" alt="Record screen"><br><b>Record.</b> Bar counter, song sections, live pitch lane, lyrics and scored takes.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/guide-cleanup.png" alt="Clean up the take"><br><b>Audio specialist.</b> Booth reports what it heard and offers clean-up options, each with a preview.</td>
    <td><img src="docs/screenshots/guide-tempo.png" alt="Find the tempo"><br><b>Music producer.</b> Tempos found in your phrasing, previewed with a click.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/guide-chords.png" alt="Chords for your melody"><br><b>Music composer.</b> Chords picked bar by bar from the notes you sang.</td>
    <td><img src="docs/screenshots/vocal.png" alt="Vocal sound"><br><b>Your vocal sound.</b> Presets and a four-stage chain in singer words.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/drums.png" alt="Drum sound picker"><br><b>Drum sound.</b> Four kits plus pattern, swing, feel and fills.</td>
    <td><img src="docs/screenshots/windows-studio.png" alt="Booth for Windows"><br><b>Booth for Windows.</b> The same app, driving FL Studio.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/windows-ideas.png" alt="Three ideas for my vocal"><br><b>Three ideas for my vocal.</b> 🪟 The same part of your song, three ways, equally loud.</td>
    <td><img src="docs/screenshots/windows-vocal.png" alt="Tuning and harmonies"><br><b>Tuning and harmonies.</b> 🪟 Made from your own take.</td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/windows-memory-start.png" alt="A new song set up the way you usually work"><br><b>Booth remembers.</b> 🪟 A new song, set up the way you usually work.</td>
    <td><img src="docs/screenshots/windows-setup.png" alt="Setup assistant"><br><b>Setup assistant.</b> 🪟 Mic and headphones checked before the first take.</td>
  </tr>
</table>

The Mac screenshots show the app driving a real Ardour. The Windows ones show the real app with sample songs, without FL
Studio attached. More in [windows/README.md](windows/README.md#screens).

## Song names

You never have to name a song first. Booth picks a good name from what it has (the vocal file's name, the backing
track, the vibe, the key Booth heard, or the song sheet's title) and keeps improving it until you choose one
yourself. Rename any song at any time from its title or from **Your songs**. A name you give is yours: Booth never
changes it again.

## How it works

```
 Booth app (SwiftUI on Mac, Avalonia on Windows)
   │  your voice: recording, pitch, tempo, key and chord analysis, live jam band
   │  Arranger: chords, bass, drums, keys and strings that follow the song form
   │  Ask Booth: local LLM or cloud AI, using Booth's own tools
   ▼
 DAW engine interface
   ├── Ardour, running hidden, driven over its MCP server (127.0.0.1:4820/mcp)
   └── FL Studio, via generated .flp projects and headless renders
```

* **Vocal analyzer** finds where the singing is, the tempo and beat grid, the key (Krumhansl profiles over the sung
  pitch) and per-bar chords (a Viterbi pass scoring each chord against the notes sung in each bar).
* **Arranger** writes parts per genre and section with humanized timing, and follows song-sheet cues: groove, ghost
  notes, entries, drop-outs and a held last chord.
* **Jam band** runs inside Booth for low latency (AVAudioEngine on Mac, WASAPI on Windows) and hands kept bars to the
  DAW as MIDI plus your vocal.
* **Booth Drums** is a small synthesized drum instrument (Ardour Lua DSP) with four kits.
* **Voice tools** 🪟 (range, syllable counting, tuning, harmonies) and the rules behind *Three ideas* and *Booth remembers*
  run on your PC without AI.
* **Versions** are DAW snapshots plus a rendered preview, so *Compare* plays real audio and *Undo* is real.

## Build from source

**Mac** (macOS 14+, Xcode 16+ / Swift 6). Needs an Ardour build with the MCP control surface, i.e.
[umair13adil/ardour](https://github.com/umair13adil/ardour), at `~/Documents/Apps/ardour` by default (change it in
**Booth → Settings**).

```bash
swift build && swift test
./scripts/build-app.sh      # makes build/Booth.app with icon and microphone permission
open build/Booth.app
```

Songs live in `~/Music/Booth/<song>/`: a normal Ardour session plus a `booth.json` with the arrangement and versions.

| Launch flag | What it does |
|---|---|
| `-mcpPort 4821` | Talk to (and launch) Ardour on another port, e.g. beside your own Ardour. |
| `-libraryRoot <folder>` | Keep songs somewhere other than `~/Music/Booth`. |
| `-ardourHome <folder>` | Give the engine its own Ardour preferences folder. |
| `-showArdour YES` | Don't hide the engine's window. |

**Windows** (.NET 8): see [windows/README.md](windows/README.md). `.\build.ps1` runs the tests and publishes a
self-contained `Booth.exe`. There are scripts for the [Store package and the installer](windows/README.md#packages) too.

## Current limits

* The newest Windows features (Quick Vocal, three ideas, fit to my voice, tuning and harmonies, lyrics tools, setup, walkthroughs, Booth
  remembers, live playback from FL Studio) pass automated tests but are still being tried out with real singers, microphones
  and FL Studio. Expect rough edges.
* On the Mac, Booth shows your pitch but doesn't correct it yet; pitch correction there will need the free x42 Autotune plugin.
* Tuning and harmonies need one voice at a time, and aren't in the guided steps yet; add them in the Studio afterwards.
* The tempo finder assumes a steady tempo in 4/4. Rubato takes get the closest steady tempo, or stay free-time.
* Chords stay in the detected key (no borrowed or secondary chords yet).
* On FL Studio, Booth sets levels through note velocity; mixer and effect control are on the way.

## Privacy

Your recordings stay on your computer, and Booth has no account and no analytics. [What Booth uses and what a cloud AI gets](https://www.seednseeds.com/booth/privacy/).

## License

MIT, see [LICENSE](LICENSE). Ardour is GPL-2.0 and runs as a separate program. FL Studio is a product of Image-Line
and is not bundled.
