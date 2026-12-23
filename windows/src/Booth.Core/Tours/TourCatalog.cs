using static Booth.Core.Tours.TourArt;

namespace Booth.Core.Tours;

/// Every walkthrough. To add one for a new feature, add it here and name the button command or the view that opens
/// the feature: nothing in that feature's own code has to change. A walkthrough whose button and view don't exist in
/// this build never plays and isn't listed in Settings.
/// In the words, {daw} is the studio program Booth is set to use.
public static class TourCatalog
{
    static readonly string[] Band = ["Your voice", "Keys", "Bass", "Drums"];

    public static readonly Tour[] All =
    [
        // ---------- ways to start ----------
        new("record", "Record my voice",
            new(Sing, "Sing over a click and chords", "Booth plays guide chords in your key and tempo. The intro gives you four bars to get ready.", "Your voice"),
            new(Takes, "Every take is kept", "Sing it as often as you like. Each take shows how much of it was in key. Tap the one you want in the song.", "72% in key", "81% in key", "93% in key"),
            new(Lanes, "Then build your band", "Press “Build my band” and Booth puts keys, bass and drums around your take.", Band))
        { Clicks = ["PickMode/band"], Views = ["RecordView"] },

        new("quick", "Quick Vocal",
            new(TourArt.File, "Drop in a beat", "Any MP3, WAV or M4A. Booth finds its tempo, so echoes land in time.", "type beat.mp3", "Tempo found"),
            new(Sing, "Sing on top", "Put headphones on and press Record. Booth lines your take up with the beat.", "Your voice"),
            new(Sliders, "Pick a sound, check it, save", "Nudge the sliders, then hear the mix as on a phone, in earbuds or in a car. Save it when it sounds right.", "Clarity", "Warmth", "Echo", "Space"))
        { Views = ["QuickVocalView"] },

        new("raw", "Sing it raw",
            new(Sing, "Just sing", "No click and no chords. Any tempo, any key, the way you hear it in your head.", "Your voice"),
            new(Chords, "Booth finds the song in it", "It works out your tempo and key, then picks chords that fit the notes you sang.", "Am", "F", "C", "G"),
            new(Steps, "Step by step", "You hear the options at every step and keep the one you like, until the track is finished.", "Clean, even level", "Vocal effects", "Tempo and beat grid", "Key and chords"))
        { Clicks = ["PickMode/raw"] },

        new("over", "Sing over a song",
            new(TourArt.File, "Bring a backing track", "Choose the song you want to sing over. Booth takes the tempo from it.", "backing track.mp3", "Tempo found"),
            new(Sing, "Record on top", "The track plays in your headphones while you sing, so only your voice goes into the mic.", "Your voice"),
            new(Steps, "Finish it step by step", "Booth cleans up your voice, gives it a sound and mixes it with the track.", "Clean, even level", "Vocal effects", "Balanced mix", "Mastered track"))
        { Clicks = ["PickMode/overSong"] },

        new("file", "Use a vocal I have",
            new(TourArt.File, "Bring your vocal", "A voice memo, WAV, M4A or MP3. Your original file isn't changed.", "voice memo.m4a", "Booth heard it"),
            new(Chords, "Booth listens to it", "It finds the tempo and key, and picks chords that fit what you sang.", "Dm", "B♭", "F", "C"),
            new(Lanes, "And builds around it", "You choose the sound, chords and band step by step. Your voice stays in front.", Band))
        { Clicks = ["PickMode/file"] },

        new("sheet", "From a song sheet",
            new(Paste, "Paste the whole sheet", "Copy a song sheet from Gemini, ChatGPT or Claude. Booth reads the key, tempo, sections and chords.",
                "Key: D minor", "Tempo: 84 BPM", "[Verse: 8 bars]", "| Dm | Bb | Gm | A7 |", "D minor · 84 BPM · 8 bars"),
            new(Lanes, "Booth builds the band first", "The band plays your sheet, bar by bar, before you sing a note.", "Keys", "Bass", "Drums"),
            new(Words, "Then you sing", "After a quick sound check, each part shows its lyric cue as you record.", "Verse", "First line of your verse", "Second line of your verse"))
        { Clicks = ["PickMode/sheet"] },

        new("jam", "Jam live",
            new(Sing, "Start singing", "Put headphones on and sing anything. There's nothing to set up first.", "Your voice"),
            new(Chords, "The band follows you", "It finds your key in the first few bars and picks each next chord to fit. Sing louder and it builds.", "C", "Am", "F", "G"),
            new(SongMap, "Keep the best part", "When you stop, choose 8, 16 or 32 bars. Booth turns them into a song.", "Warming up", "The good bit", "Ending"))
        { Clicks = ["PickMode/jam"], Views = ["JamView"] },

        // ---------- making the song ----------
        new("soundcheck", "Sound check",
            new(Mic, "Check your mic", "Sing a line at full voice. The bar tells you if you're too quiet, too loud or just right.", "A bit quiet", "Just right"),
            new(Lanes, "Check your headphones", "Play the band and set the volume, so you hear it and yourself clearly.", "Keys", "Bass", "Drums"),
            new(Sing, "Find your first note", "Sing it until Booth hears the right note. Then press “Record now”.", "Your first note"))
        { Views = ["SoundCheckView"] },

        new("guide", "Guided steps",
            new(Cards, "Listen, then choose", "Each step gives you a few options. Press Preview to hear one with your own voice.", "Clean", "Warm", "Radio"),
            new(Steps, "The list shows what's left", "Keep an option or skip the step. Click any finished step to go back and change it.", "A vocal take", "Clean, even level", "Vocal effects", "Tempo and beat grid"),
            new(Master, "It ends with a finished track", "The last step renders the whole song, masters it and saves a WAV.", "Your mix", "Mastered"))
        { Views = ["GuideView"] },

        new("studio", "The studio",
            new(Lanes, "Your whole song", "Each row is one part. The blocks show where it plays. Use the slider for its level and M to mute it.", Band),
            new(Cards, "Change it with one tap", "Buttons like “Warmer” or “Chorus lift” change the whole song. Tap a sound name to swap the instrument.", "Warmer", "New chords", "Chorus lift"),
            new(Versions, "You can always go back", "Changes are kept as versions along the top, so nothing you try is lost.", "v1", "v2", "v3"))
        { Views = ["StudioView"] },

        new("onetap", "One-tap changes",
            new(Cards, "One tap, one change", "Booth rewrites the parts for you. It doesn't use any AI, so it's free.", "More upbeat", "Stripped back", "Add strings"),
            new(Versions, "It becomes a new version", "Compare it with the one before. If you liked that better, go back to it.", "Before", "After"))
        { Clicks = ["OneTapChange"], Then = "Booth makes the change you tapped when you close this." },

        new("versions", "Versions",
            new(Versions, "Every version is still here", "Click a version at the top to bring that whole song back: its band, chords and mix.", "v1", "v2", "v3"),
            new(Jump, "Compare them at the same spot", "“Compare with” plays another version from where you are now. It doesn't change your song.", "Verse", "Chorus", "Verse 2"))
        { Clicks = ["RestoreVersion", "CompareWith"], Then = "Booth opens the version you clicked when you close this." },

        new("sounds", "Pick a sound",
            new(Cards, "Swap the instrument", "Choose another sound for this part. The notes stay the same.", "Soft piano", "Rhodes", "Warm organ"),
            new(Sliders, "Shape the drummer", "For drums you also choose the pattern, how much it swings, how human it feels and how many fills it plays.", "Swing", "Feel", "Fills"))
        { Views = ["SoundSheet"] },

        new("vocal", "Vocal sound",
            new(Cards, "Start from a sound", "Pick the one closest to what you want.", "Clean", "Warm", "Big Room"),
            new(Sliders, "Then make it yours", "Tone makes your voice darker or brighter. Smoothness evens it out. Echo and Space put it in a room.", "Tone", "Smoothness", "Echo", "Space"),
            new(Sing, "Listen as you go", "Press Listen to hear your own take with the sound on it. Your recording itself never changes.", "Your voice"))
        { Views = ["VocalSheet"] },

        new("ask", "Ask Booth",
            new(Chat, "Say it in your own words", "Type what you want to change, the way you'd say it to a producer.", "Drums lighter in verse 2", "Done. The drums are softer in verse 2."),
            new(Chat, "Simple asks are free", "Booth does things like play, undo or “mute the bass” itself. The line under the box tells you before you send.", "Mute the bass", "Bass muted. Free, no AI used."),
            new(Versions, "Undo is one click", "Don't like the answer? Press Undo and the song is back as it was.", "Before", "After"))
        { Clicks = ["Ask"] },

        new("player", "The player",
            new(Jump, "Move around your song", "Click any part to jump to it, or use the arrows to go to the next one.", "Intro", "Verse", "Chorus", "Outro"),
            new(SongMap, "Loop a part", "Loop plays the part you're in again and again. Keyboard: Space to play, L to loop, M to mute.", "Intro", "Verse", "Chorus", "Outro"))
        { Clicks = ["ToggleLoop", "PrevPart", "NextPart"] },

        new("redo", "Redo a step",
            new(Steps, "Go back to any step", "Open any step, choose something else and keep it. Your other choices stay.", "Clean, even level", "Vocal effects", "Key and chords", "Band parts"),
            new(Master, "Then render once more", "The song you had stays as it is until you render the whole track again.", "Your new choices", "Finished again"))
        { Clicks = ["OpenGuide"] },

        new("master", "Master & export",
            new(Master, "Loud, even and clean", "Mastering glues the mix together and brings it up to full level without clipping.", "Your mix", "Mastered"),
            new(TourArt.File, "A file you can share", "Booth saves a WAV in the song's folder. Pick another style above “Tell Booth what to change” and master again any time.", "your song.wav", "Ready to share"))
        { Clicks = ["Master"], Then = "Booth starts the master when you close this." },

        new("daw", "Open in {daw}",
            new(HandOff, "The real project, not just a file", "Your song opens in {daw} with every part on its own track, ready to edit.", "Booth", "{daw}"),
            new(Versions, "Booth keeps its own versions", "The song in Booth stays as it is, so you can always come back to it here.", "v1", "v2", "v3"))
        { Clicks = ["OpenInDaw"], Then = "Booth opens your song when you close this." },

        new("settings", "Settings",
            new(HandOff, "Your studio program", "Tell Booth where your studio program is. It plays the band and saves your song as a real project.", "Booth", "{daw}"),
            new(Chat, "Who answers Ask Booth", "Use a model on this computer for free, or a cloud AI with your own key. The monthly budget keeps the cost in check.", "Make the chorus bigger", "Chorus lifted."))
        { Views = ["SettingsSheet"] },

        // ---------- features still in their own pull requests: these start playing when those are merged ----------
        new("ideas", "Three ideas for my vocal",
            new(TourArt.File, "Give Booth one vocal", "It listens for your tempo, key, mood and where the parts are.", "your vocal.wav", "What Booth heard"),
            new(Cards, "Hear three productions of it", "One close to what you asked for, one with a different feel, and one surprise.", "Closest match", "Different feel", "Surprise"),
            new(Versions, "Switch at the same spot", "Press 1, 2 or 3 while it plays to compare them. Keep the one you like and carry on from there.", "1", "2", "3"))
        { Views = ["IdeasView"] },

        new("fit", "Fit to my voice",
            new(TourArt.Range, "Find your comfortable range", "Sing from low to high once. Booth remembers which notes are easy for you.", "Your range", "Low to high"),
            new(TourArt.Range, "Move the song to fit", "Booth looks for notes that are too high or too low and suggests a better key. You decide.", "The tune", "Your range"))
        { Views = ["FitSheet"] },

        new("tuning", "Harmonies and tuning",
            new(Voices, "More of your own voice", "Booth makes backing voices from your take: a double, or harmonies above and below.", "You", "Above", "Below"),
            new(Sliders, "Tune as much as you like", "A little catches the notes that drifted. All the way up gives the modern pop sound.", "Tuning", "Harmony level"))
        { Clicks = ["PickHarmony"] },

        new("words", "Help me write",
            new(Sing, "Hum your tune", "No words needed. Booth counts the syllables and the held notes.", "Your tune"),
            new(Words, "Get words that fit it", "Say what the song is about and Booth suggests lines that match your rhythm.", "Your words", "A line that fits your tune", "Another one that fits"),
            new(Paste, "Change anything", "Edit any word. Booth keeps counting, so you can see if the line still fits.", "A line that fits your tune", "8 of 8 syllables"))
        { Views = ["LyricHelpView"] },

        new("lyrics", "Your lyrics",
            new(Paste, "Keep your words in one place", "Write or paste lyrics here. They're saved as you type and don't need a song.", "First line", "Second line", "Third line", "Saved"),
            new(HandOff, "Use them in any song", "Each song gets its own copy, so changing the words here never changes a song unless you ask.", "Your lyrics", "Your song"))
        { Clicks = ["ShowLyrics"], Views = ["LyricPickSheet"] },

        new("boothsheet", "Vocal booth sheet",
            new(Paste, "Your lyrics, marked for singing", "Booth marks where to breathe, hold, push and sing softly. Your words stay exactly as they are.", "First line  /  breathe", "Second line  —  hold", "Third line, softly", "Marked up"),
            new(Words, "The words move with the beat", "In the booth, the line to sing lights up in large letters while you record.", "Verse", "The line you're singing now", "The line that comes next"),
            new(Takes, "Your takes are logged", "Mark lines good or redo after a take, so you know what to sing again.", "Verse good", "Chorus redo", "All good"))
        { Views = ["BoothSheetView"] },

        new("memory", "What Booth remembers",
            new(Steps, "Booth learns how you work", "After a couple of songs it knows your usual genre, tempo, key and sound, and starts new songs from them.", "Genre and mood", "Tempo and key", "Drums", "Vocal sound"),
            new(Cards, "You stay in charge", "Turn it off, leave a song out or forget everything. It's worked out and kept on this computer.", "Use it", "Leave a song out", "Forget it all"))
        { Views = ["MemorySheet"] },
    ];

    public static Tour Find(string id) => All.First(t => t.Id == id);
    public static Tour? ForView(string view) => All.FirstOrDefault(t => t.Views.Contains(view));
    /// The walkthrough for a button: by command, or by command and the value it carries.
    public static Tour? ForClick(string command, string? value) =>
        All.FirstOrDefault(t => t.Clicks.Contains(command) || (value is not null && t.Clicks.Contains($"{command}/{value}")));
}
