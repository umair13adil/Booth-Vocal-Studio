# Running tonight's PC test (for Claude, over Remote Control in E:\Apps)

Tests `main` in umair13adil/booth, which has PRs 15 to 25 (merged 2026-12-22 through PR 26). The old test branch `claude/project-thread-2s8ozg` is out of date.
Nothing runs on the PC until Umair says it is on.
Umair's checklist: https://claude.ai/artifact/JDbuj4A9mBYmT5eQqN5gpK

1. Copy both `.ps1` files to `E:\Apps\booth-test-scripts` and run `powershell -ExecutionPolicy Bypass -File 1-prepare.ps1`.
2. loopMIDI: `winget install TobiasErichsen.loopMIDI` (Umair accepts the Windows prompt). Umair adds the two ports, `Booth` and
   `Booth Reply`, in its window. They must exist before FL Studio starts.
3. FL Studio and Booth closed: run `2-measure.ps1 -Vocals "a.wav","b.wav"` with one or two real vocals.
   Umair's takes are in `Music\Booth\<song>\Takes`. Never close an FL Studio Umair opened; ask.
   Call it with `powershell -ExecutionPolicy Bypass -Command "& .\2-measure.ps1 -Vocals 'a.wav','b.wav'"`: with -File, a list arrives as one string.
4. Read the three logs, then tell Umair to open "Booth test".

FL Studio is closed for everything except the live playback check, which comes last.
After a fix is merged to main: close Booth, run `1-prepare.ps1` again (it updates and rebuilds). To try a fix before it is merged, add `-Branch <its branch>`.

Going back: open "Booth" on the desktop; it was never touched. Settings and songs as they were are in
`E:\Apps\booth-backup-2026-12-22`. To drop the measured levels, delete `%APPDATA%\Booth\fl-levels.json`.
Songs in jazz, funk, rock or house, or on the rock or funk kit, don't show in the current Booth until it is updated to main; the files are safe.
Both versions share `%APPDATA%\Booth` and the songs folder, so close one before opening the other.
Updating the current Booth (`E:\Apps\booth`) to main is a separate step after the test, only with Umair's yes.
Clean up later, with Umair's yes: `git -C E:\Apps\booth worktree remove E:\Apps\booth-test`, `E:\Apps\booth test out`, the shortcut.
