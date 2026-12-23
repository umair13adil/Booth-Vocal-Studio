# Launch checklist

## 1. Ready to release

- [ ] The Windows checks in pull requests [#34](https://github.com/umair13adil/booth/pull/34),
      [#35](https://github.com/umair13adil/booth/pull/35) and [#36](https://github.com/umair13adil/booth/pull/36) are done on a real PC, with
      a real microphone and FL Studio.
- [ ] Look up "Booth" and "Booth Vocal Studio" as trademarks for music software. Nobody has checked yet.
- [ ] `<Version>` in `src/Booth.App/Booth.App.csproj` is right.

## 2. GitHub release

```powershell
winget install JRSoftware.InnoSetup      # once
cd windows
.\build-installer.ps1
```

- [ ] Install `publish\BoothVocalStudio-<version>-setup.exe`, open Booth, install it again over itself, uninstall it.
- [ ] Make a release with the tag `v<version>` and upload exactly that file.
- [ ] The installer isn't signed, so Windows SmartScreen warns people ("Windows protected your PC" › **More info** › **Run anyway**). Say so in
      the release notes, or get a code signing certificate first. The Store version has no such warning.

## 3. Microsoft Store

- [ ] Follow [STORE.md](STORE.md). Once it is live, `winget install 9NDKR1RHMDLW --source msstore` works by itself.

## 4. WinGet

Only after the GitHub release is public, because WinGet downloads it to check.

- [ ] `winget validate --manifest publish\winget\manifests\u\UmairAdil\BoothVocalStudio\<version>`
- [ ] As administrator: `winget settings --enable LocalManifestFiles`, then `winget install --manifest <the same folder>`.
- [ ] Copy that folder into a fork of [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) at the same path and open a pull
      request with only that in it.

Raise the version and build again for every release; the manifests are made with it. The drafts are in `installer/winget`.

## 5. Tell people

Have ready: one sentence, a 30 to 60 second video of beat, voice, sound and finished song, three screenshots, the Store and GitHub links,
and what it can't do yet. Use a beat you have the rights to.

- [ ] **KVR Audio**: apply for a [developer account](https://www.kvraudio.com/submissions), add Booth as an application, then send the news.
      They put plug-ins and hosts first, want facts rather than superlatives, and generally skip news older than a month. They ask that a
      person writes to them, not an AI.
- [ ] **Bedroom Producers Blog**: write through their [contact page](https://bedroomproducersblog.com/contact/). The angle for them: free, open
      source, works offline, exports stems for any DAW.
- [ ] **Rekkerd**: send the news through the contact details on rekkerd.org. (Not checked: their page couldn't be opened from here.)

A text to start from:

> **Booth Vocal Studio**, free for Windows, takes a singer from a beat to a finished song. Drop in a beat, record, pick a vocal sound, check
> the mix as it would sound on a phone, in earbuds or in a car, and save a mastered WAV, an MP3 or stems. It works offline, with no account and
> no DAW. For producers, it also writes the song as an FL Studio project. Open source, MIT licensed.
