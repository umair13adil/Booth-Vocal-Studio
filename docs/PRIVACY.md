# Privacy

*Booth for Mac and Windows ("Booth Vocal Studio" in the Microsoft Store). Last changed: 23 December 2026.*

**Your voice stays on your computer.** Booth has no account, no ads, no analytics and no server of its own. The people who
make Booth don't receive your recordings, your songs, your lyrics or how you use the app.

## What Booth uses, and where it stays

| What | Why | Where it is |
|---|---|---|
| Your microphone | To record takes, show levels and pitch, and measure your range when you ask for it. Only on screens where Booth listens. | Recordings are files in your Music folder, under `Booth`. |
| Songs, beats and vocals you bring in | To make your song. | The same folder. |
| Lyrics | To show them while you sing. | The same folder. |
| Settings, your usual choices, and measurements of your voice (range, tone) | So new songs start the way you work. | On Windows in `%APPDATA%\Booth`, or in the app's own data folder in the Store version. You can see and erase the habits under **What Booth remembers**. |

Deleting a song in Booth deletes its folder. Uninstalling Booth leaves your songs. Uninstalling the Store version also removes
its settings.

**Quick Vocal** (Windows) works without the internet and sends nothing.

## When something leaves your computer

Only when you use one of these:

* **Ask Booth and writing help with a cloud AI.** If you pick a cloud provider and enter your own key, Booth sends that provider
  what you ask, together with the details of the song it needs: title, key, tempo, chords, levels, sections and lyrics, and, for writing
  words to a hummed tune, the number of syllables in each line. It never sends a recording. Your music habits are sent only if you
  tick that box. What the provider does with it is up to its own privacy policy. Your key is encrypted for your Windows
  account, or kept in the Keychain on a Mac.
* **Ask Booth with an AI on this computer.** Nothing you ask leaves the computer. If you ask Booth to download a model, it comes
  from Hugging Face or through Ollama, and the program that runs it from GitHub. Those sites see your internet address, as with any
  download.
* **Links.** Buttons such as **Report an AI answer** open a page in your browser. Nothing is filled in or sent for you, and
  what you write on GitHub is public.

FL Studio, Ardour and Ollama are separate programs with their own privacy policies.

## Questions

Ask on [Booth's GitHub page](https://github.com/umair13adil/booth/issues). Please don't put anything private there. If this page
changes, the old versions stay visible in its [history](https://github.com/umair13adil/booth/commits/main/docs/PRIVACY.md).
