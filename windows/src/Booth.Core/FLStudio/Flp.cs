using System.Buffers.Binary;
using System.Text;

namespace Booth.Core.FLStudio;

// Reads and writes FL Studio project files (.flp) at the event level.
//
// Ported from flp.py in Project5pi MIDI for Claude (MIT, github.com/ProjectFlowmar/project5pi-midi-for-claude),
// whose docs/FLP-FORMAT.md records the format details used here. FL's own Python API can't create channels,
// place playlist clips or render, so Booth writes the project file directly and renders with FL64.exe /R.
//
// An .flp is "FLhd" (format, channel count, PPQ) then "FLdt" holding a flat list of events.
// Each event is one id byte plus a payload whose size comes from the id:
//   0-63 -> 1 byte, 64-127 -> 2, 128-191 -> 4, 192-255 -> varint length + bytes
//   (FL 2025+, v25.2 and newer: event 172 has a 3-byte payload).
// FL processes events in order with "current object" state, so editing in place and keeping every
// unknown event as it was round-trips projects byte for byte.

public sealed class FlpException(string message) : Exception(message);

public sealed record FlpEvent(byte Id, byte[] Data)
{
    public byte[] Data { get; set; } = Data;
}

public sealed record FlpNote(int Position, int Key, int Length, int Channel, int Velocity = 100, int Pan = 64,
                             int FinePitch = 120, int Release = 64)
{
    public const int Size = 24;

    public void WriteTo(Span<byte> b)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)Math.Max(0, Position));
        BinaryPrimitives.WriteUInt16LittleEndian(b[4..], 0x4000);
        BinaryPrimitives.WriteUInt16LittleEndian(b[6..], (ushort)Channel);
        BinaryPrimitives.WriteUInt32LittleEndian(b[8..], (uint)Math.Max(0, Length));
        BinaryPrimitives.WriteUInt16LittleEndian(b[12..], (ushort)Key);
        BinaryPrimitives.WriteUInt16LittleEndian(b[14..], 0);
        b[16] = (byte)FinePitch;
        b[17] = 0;
        b[18] = (byte)Release;
        b[19] = 0;
        b[20] = (byte)Pan;
        b[21] = (byte)Math.Clamp(Velocity, 0, 127);
        b[22] = 128;
        b[23] = 128;
    }

    public static FlpNote Read(ReadOnlySpan<byte> b) => new(
        (int)BinaryPrimitives.ReadUInt32LittleEndian(b),
        BinaryPrimitives.ReadUInt16LittleEndian(b[12..]),
        (int)BinaryPrimitives.ReadUInt32LittleEndian(b[8..]),
        BinaryPrimitives.ReadUInt16LittleEndian(b[6..]),
        b[21], b[20], b[16], b[18]);
}

/// A pattern clip on the playlist (ticks; track is 1-based).
public sealed record FlpClip(int Pattern, int Track, int Position, int Length);

public sealed class FlpChannel(int id)
{
    public int Id { get; } = id;
    public string Name { get; set; } = "";
    public string Plugin { get; set; } = "";
    public string Sample { get; set; } = "";

    public string Label => Name.Length > 0 ? Name : Plugin.Length > 0 ? Plugin
        : Sample.Length > 0 ? Path.GetFileNameWithoutExtension(Sample.Replace('\\', '/')) : $"Channel {Id}";

    public override string ToString() => Plugin.Length > 0 && Plugin != Label ? $"{Label} ({Plugin})" : Label;
}

public sealed class FlpProject
{
    public const byte SongMode = 9, ChannelNew = 64, PatternNew = 65, ArrangementNew = 99, ArrangementCurrent = 100;
    public const byte MarkerPos = 148, MarkerName = 205, MarkerNum = 33, MarkerDen = 34;
    public const byte Tempo = 156, PatternName = 193, Title = 194, Comment = 195, GenreEv = 206, Artists = 207;
    public const byte SamplePath = 196, Version = 199, PluginInternal = 201, ChannelName = 203;
    public const byte Notes = 224, Unknown226 = 226, Playlist = 233, TrackData = 238, TrackName = 239;
    public const byte MixerInsert = 22, LayerChild = 94, MixerSlot = 98, RoutedTo = 143, InsertFlags = 236;
    public const int PatternBase = 20480;

    static readonly byte[] Fl24Tail = Convert.FromHexString("00000000000000000000f03f0000000000000000");
    static readonly byte[] Fl26Tail = Convert.FromHexString("00000000000000000000f03f00000000ffffffff0000000000000000");

    public byte[] Header { get; private set; }
    public List<FlpEvent> Events { get; private set; }
    int? measuredItemSize;

    public FlpProject(byte[] header, List<FlpEvent> events)
    {
        Header = header;
        Events = events;
    }

    // ---------- load / save ----------

    public static FlpProject Load(string path) => Parse(File.ReadAllBytes(path));

    public static FlpProject Parse(byte[] data)
    {
        if (data.Length < 8 || Encoding.ASCII.GetString(data, 0, 4) != "FLhd")
            throw new FlpException("not an FL Studio project (missing FLhd header)");
        var hl = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
        var header = data.AsSpan(8, hl).ToArray();
        var o = 8 + hl;
        if (Encoding.ASCII.GetString(data, o, 4) != "FLdt") throw new FlpException("missing FLdt data chunk");
        o += 8;
        var events = new List<FlpEvent>();
        var fl25 = false;
        var n = data.Length;
        while (o < n)
        {
            var id = data[o++];
            int size;
            if (id == 172 && fl25) size = 3;
            else if (id < 64) size = 1;
            else if (id < 128) size = 2;
            else if (id < 192) size = 4;
            else
            {
                size = 0;
                var shift = 0;
                while (true)
                {
                    if (o >= n) throw new FlpException("truncated varint");
                    var x = data[o++];
                    size |= (x & 0x7F) << shift;
                    shift += 7;
                    if ((x & 0x80) == 0) break;
                }
            }
            if (o + size > n) throw new FlpException($"truncated event {id} at byte {o}");
            var payload = data.AsSpan(o, size).ToArray();
            events.Add(new FlpEvent(id, payload));
            o += size;
            if (id == Version)
            {
                var major = Encoding.ASCII.GetString(payload).Split('.')[0];
                if (int.TryParse(major, out var m)) fl25 = m >= 25;
            }
        }
        return new FlpProject(header, events);
    }

    public byte[] ToBytes()
    {
        using var body = new MemoryStream();
        foreach (var e in Events)
        {
            body.WriteByte(e.Id);
            if (e.Id >= 192) WriteVarint(body, e.Data.Length);
            body.Write(e.Data);
        }
        using var output = new MemoryStream();
        output.Write("FLhd"u8);
        Span<byte> u32 = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)Header.Length);
        output.Write(u32);
        output.Write(Header);
        output.Write("FLdt"u8);
        BinaryPrimitives.WriteUInt32LittleEndian(u32, (uint)body.Length);
        output.Write(u32);
        body.Position = 0;
        body.CopyTo(output);
        return output.ToArray();
    }

    public void Save(string path)
    {
        var tmp = path + ".tmp";
        File.WriteAllBytes(tmp, ToBytes());
        File.Move(tmp, path, overwrite: true);
    }

    static void WriteVarint(Stream s, int n)
    {
        while (true)
        {
            var x = (byte)(n & 0x7F);
            n >>= 7;
            s.WriteByte((byte)(x | (n != 0 ? 0x80 : 0)));
            if (n == 0) return;
        }
    }

    public static string Utf16(byte[] b) => Encoding.Unicode.GetString(b).TrimEnd('\0');
    public static byte[] ToUtf16(string s) => Encoding.Unicode.GetBytes(s + "\0");
    static byte[] U16(int v) { var b = new byte[2]; BinaryPrimitives.WriteUInt16LittleEndian(b, (ushort)v); return b; }
    static byte[] I32(int v) { var b = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(b, v); return b; }
    static int ReadU16(byte[] b) => BinaryPrimitives.ReadUInt16LittleEndian(b);

    // ---------- properties ----------

    public int Ppq => BinaryPrimitives.ReadUInt16LittleEndian(Header.AsSpan(4));

    public string VersionString =>
        Events.FirstOrDefault(e => e.Id == Version) is { } e ? Encoding.ASCII.GetString(e.Data).TrimEnd('\0') : "0";

    public int MajorVersion => int.TryParse(VersionString.Split('.')[0], out var m) ? m : 0;

    public double? TempoBpm
    {
        get => Events.FirstOrDefault(e => e.Id == Tempo) is { } e ? BinaryPrimitives.ReadUInt32LittleEndian(e.Data) / 1000.0 : null;
        set
        {
            if (value is not double bpm || bpm < 10 || bpm > 522) throw new FlpException("tempo must be between 10 and 522 BPM");
            var e = Events.FirstOrDefault(x => x.Id == Tempo) ?? throw new FlpException("this project has no tempo event");
            var b = new byte[4];
            BinaryPrimitives.WriteUInt32LittleEndian(b, (uint)Math.Round(bpm * 1000));
            e.Data = b;
        }
    }

    /// Song info FL writes into rendered files. null = leave as is.
    public void SetInfo(string? title = null, string? artist = null, string? genre = null, string? comment = null)
    {
        foreach (var (id, val) in new[] { (Title, title), (Artists, artist), (GenreEv, genre), (Comment, comment) })
        {
            if (val is null) continue;
            var e = Events.FirstOrDefault(x => x.Id == id);
            if (e is not null) { e.Data = ToUtf16(val); continue; }
            var vi = Events.FindIndex(x => x.Id == Version);
            Events.Insert(vi < 0 ? 0 : vi + 1, new FlpEvent(id, ToUtf16(val)));
        }
    }

    /// Song mode makes a command-line render play the playlist, not one pattern.
    public void SetSongMode(bool on = true)
    {
        var v = new[] { (byte)(on ? 1 : 0) };
        var e = Events.FirstOrDefault(x => x.Id == SongMode);
        if (e is not null) e.Data = v;
        else Events.Insert(Math.Min(1, Events.Count), new FlpEvent(SongMode, v));
    }

    // ---------- channels ----------

    public List<FlpChannel> Channels()
    {
        var output = new List<FlpChannel>();
        FlpChannel? cur = null;
        foreach (var e in Events)
        {
            if (e.Id == ChannelNew) { cur = new FlpChannel(ReadU16(e.Data)); output.Add(cur); }
            else if (e.Id is MixerSlot or InsertFlags or ArrangementNew) cur = null;   // mixer/playlist reuse name events
            else if (cur is not null)
            {
                if (e.Id == ChannelName && cur.Name.Length == 0) cur.Name = Utf16(e.Data);
                else if (e.Id == PluginInternal && cur.Plugin.Length == 0) cur.Plugin = Utf16(e.Data);
                else if (e.Id == SamplePath && cur.Sample.Length == 0) cur.Sample = Utf16(e.Data);
            }
        }
        return output;
    }

    int ChannelSectionEnd()
    {
        var i = Events.FindIndex(e => e.Id is MixerSlot or InsertFlags or ArrangementNew);
        return i < 0 ? Events.Count : i;
    }

    /// [(channel id, events)] for every channel; pattern events FL interleaves are left out.
    public List<(int Id, List<FlpEvent> Block)> ChannelBlocks()
    {
        var end = ChannelSectionEnd();
        var starts = new List<int>();
        for (var i = 0; i < end; i++) if (Events[i].Id == ChannelNew) starts.Add(i);
        var output = new List<(int, List<FlpEvent>)>();
        for (var k = 0; k < starts.Count; k++)
        {
            var a = starts[k];
            var b = k + 1 < starts.Count ? starts[k + 1] : end;
            var block = Events.Skip(a).Take(b - a)
                .Where(e => e.Id is not (PatternNew or PatternName or Notes))
                .Select(e => new FlpEvent(e.Id, (byte[])e.Data.Clone())).ToList();
            output.Add((ReadU16(Events[a].Data), block));
        }
        return output;
    }

    void UpdateChannelCount()
    {
        var n = Events.Count(e => e.Id == ChannelNew);
        var h = (byte[])Header.Clone();
        BinaryPrimitives.WriteUInt16LittleEndian(h.AsSpan(2), (ushort)n);
        Header = h;
    }

    /// Appends a copy of a channel's events as a new channel. Returns the new channel id.
    public int AddChannelBlock(List<FlpEvent> block, string? name = null, string? sample = null, int? route = 0, int? insert = null)
    {
        var ids = ChannelBlocks().Select(c => c.Id).ToList();
        var newId = (ids.Count == 0 ? -1 : ids.Max()) + 1;
        var blk = block.Select(e => new FlpEvent(e.Id, (byte[])e.Data.Clone())).ToList();
        blk[0] = new FlpEvent(ChannelNew, U16(newId));
        var namedOnce = false;
        foreach (var e in blk)
        {
            if (name is not null && e.Id == ChannelName && !namedOnce) { e.Data = ToUtf16(name); namedOnce = true; }
            else if (sample is not null && e.Id == SamplePath) e.Data = ToUtf16(sample.Replace('/', '\\'));
            else if (route is int r && e.Id == RoutedTo) e.Data = I32(r);
            else if (insert is int m && e.Id == MixerInsert) e.Data = [(byte)m];
        }
        if (name is not null && !namedOnce) blk.Insert(1, new FlpEvent(ChannelName, ToUtf16(name)));
        Events.InsertRange(ChannelSectionEnd(), blk);
        UpdateChannelCount();
        return newId;
    }

    /// A plain Sampler channel to clone (has a sample path, no plugin).
    public List<FlpEvent>? SamplerBlock()
    {
        foreach (var (_, blk) in ChannelBlocks())
        {
            var plugin = blk.FirstOrDefault(e => e.Id == PluginInternal) is { } p ? Utf16(p.Data) : "";
            if (blk.Any(e => e.Id == SamplePath) && plugin.Length == 0) return blk;
        }
        return null;
    }

    /// New channel that plays one audio file (pitched by key like FL's Sampler: C5 = 60 plays it as recorded).
    public int AddSampler(string name, string sample, FlpProject? donor = null, int route = 0)
    {
        var blk = donor?.SamplerBlock() ?? SamplerBlock()
                  ?? throw new FlpException("no Sampler channel to copy; use a donor project such as FL's Basic template");
        if (!File.Exists(sample)) throw new FlpException($"sample not found: {sample}");
        return AddChannelBlock(blk, name, Path.GetFullPath(sample), route);
    }

    /// Copies an instrument channel (plugin + its settings) from another project. It keeps the number of the mixer insert
    /// it played through, which may be another instrument's insert here, unless `insert` says where it goes.
    public int CopyChannelFrom(FlpProject other, FlpChannel channel, string? name = null, int route = 0, int? insert = null)
    {
        var blk = other.ChannelBlocks().First(c => c.Id == channel.Id).Block;
        return AddChannelBlock(blk, name ?? channel.Label, route: route, insert: insert);
    }

    public FlpChannel? FindChannel(string name)
    {
        var chans = Channels();
        var low = name.ToLowerInvariant();
        return chans.FirstOrDefault(c => c.Label.ToLowerInvariant() == low)
               ?? chans.FirstOrDefault(c => c.Plugin.ToLowerInvariant() == low)
               ?? chans.FirstOrDefault(c => c.Label.ToLowerInvariant().Contains(low));
    }

    /// Removes channels (and nothing else). Notes that point at them must be gone first.
    public void RemoveChannels(ISet<int> ids)
    {
        var end = ChannelSectionEnd();
        var keep = new List<FlpEvent>();
        var dropping = false;
        for (var i = 0; i < Events.Count; i++)
        {
            var e = Events[i];
            if (i < end && e.Id == ChannelNew) dropping = ids.Contains(ReadU16(e.Data));
            if (i >= end) dropping = false;
            // pattern events FL interleaves inside channel blocks always survive
            if (dropping && e.Id is not (PatternNew or PatternName or Notes)) continue;
            keep.Add(e);
        }
        Events = keep;
        UpdateChannelCount();
    }

    /// Drops every channel no note plays, and numbers the rest from 0. FL Studio loads every channel's plugin and samples
    /// when it opens a project, so a short clip built on a template shouldn't carry the template's unused instruments.
    public void KeepPlayedChannels()
    {
        var played = Patterns().Values.SelectMany(n => n).Select(n => n.Channel).ToHashSet();
        var blocks = ChannelBlocks();
        // A Layer channel plays through other channels, so leave a project that uses one as it is.
        if (!blocks.Any(b => played.Contains(b.Id)) || blocks.Any(b => played.Contains(b.Id) && b.Block.Any(e => e.Id == LayerChild))) return;
        RemoveChannels(blocks.Select(b => b.Id).Where(id => !played.Contains(id)).ToHashSet());
        var number = Channels().Select((c, i) => (c.Id, i)).ToDictionary(x => x.Id, x => x.i);
        foreach (var e in Events)
        {
            if (e.Id == ChannelNew) e.Data = U16(number[ReadU16(e.Data)]);
            else if (e.Id == Notes)
                for (var i = 0; i + FlpNote.Size <= e.Data.Length; i += FlpNote.Size)
                    if (number.TryGetValue(BinaryPrimitives.ReadUInt16LittleEndian(e.Data.AsSpan(i + 6)), out var n))
                        BinaryPrimitives.WriteUInt16LittleEndian(e.Data.AsSpan(i + 6), (ushort)n);
        }
    }

    // ---------- patterns ----------

    public List<int> PatternIds() =>
        Events.Where(e => e.Id == PatternNew).Select(e => ReadU16(e.Data)).Distinct().Order().ToList();

    public Dictionary<int, List<FlpNote>> Patterns()
    {
        var output = new Dictionary<int, List<FlpNote>>();
        int? cur = null;
        foreach (var e in Events)
        {
            if (e.Id == PatternNew) cur = ReadU16(e.Data);
            else if (e.Id == Notes && cur is int p)
            {
                if (!output.TryGetValue(p, out var list)) output[p] = list = [];
                for (var i = 0; i + FlpNote.Size <= e.Data.Length; i += FlpNote.Size)
                    list.Add(FlpNote.Read(e.Data.AsSpan(i, FlpNote.Size)));
            }
        }
        return output;
    }

    public Dictionary<int, string> PatternNames()
    {
        var output = new Dictionary<int, string>();
        int? cur = null;
        foreach (var e in Events)
        {
            if (e.Id == PatternNew) cur = ReadU16(e.Data);
            else if (e.Id == PatternName && cur is int p) output[p] = Utf16(e.Data);
        }
        return output;
    }

    /// Removes all notes from all patterns (pattern headers stay, now empty).
    public void ClearPatterns() => Events.RemoveAll(e => e.Id == Notes);

    int PatternInsertIndex()
    {
        var firstChan = Events.FindIndex(e => e.Id == ChannelNew);
        if (firstChan < 0) throw new FlpException("project has no channels; start from a template that has instruments");
        var lastPat = -1;
        for (var i = 0; i < firstChan; i++)
            if (Events[i].Id is PatternNew or Notes or PatternName) lastPat = i;
        if (lastPat >= 0) return lastPat + 1;
        var u = Events.FindIndex(0, firstChan, e => e.Id == Unknown226);
        return u >= 0 ? u : firstChan;
    }

    /// Adds a new pattern holding these notes. Returns its pattern id.
    public int AddPattern(IEnumerable<FlpNote> notes, string name = "")
    {
        var ids = PatternIds();
        var pid = (ids.Count == 0 ? 0 : ids.Max()) + 1;
        var sorted = notes.OrderBy(n => n.Position).ThenBy(n => n.Key).ToList();
        var data = new byte[sorted.Count * FlpNote.Size];
        for (var i = 0; i < sorted.Count; i++) sorted[i].WriteTo(data.AsSpan(i * FlpNote.Size));
        var block = new List<FlpEvent> { new(PatternNew, U16(pid)) };
        if (name.Length > 0) block.Add(new FlpEvent(PatternName, ToUtf16(name)));
        block.Add(new FlpEvent(Notes, data));
        Events.InsertRange(PatternInsertIndex(), block);
        return pid;
    }

    // ---------- playlist ----------

    List<int> PlaylistIndexes() =>
        Events.Select((e, i) => (e, i)).Where(x => x.e.Id == Playlist).Select(x => x.i).ToList();

    int PlaylistIndex()
    {
        var idx = PlaylistIndexes();
        if (idx.Count == 0) throw new FlpException("project has no playlist; start from a template saved in FL Studio 12 or newer");
        var cur = 0;
        foreach (var e in Events) if (e.Id == ArrangementCurrent) cur = ReadU16(e.Data);
        return cur < idx.Count ? idx[cur] : idx[0];
    }

    /// Bytes per playlist item: measured from the file's own items, else from its version
    /// (<= 20.9: 32, 20.99-24.1: 60, 24.2-2025: 80, 2026: 88).
    public int ItemSize()
    {
        if (measuredItemSize is int m) return m;
        var d = Events[PlaylistIndex()].Data;
        foreach (var size in new[] { 88, 80, 60, 32 })
        {
            if (d.Length == 0 || d.Length % size != 0) continue;
            var ok = true;
            for (var i = 0; i < d.Length && ok; i += size)
                ok = BinaryPrimitives.ReadUInt16LittleEndian(d.AsSpan(i + 4)) == PatternBase;
            if (ok) { measuredItemSize = size; return size; }
        }
        var parts = (VersionString.Split('.').Concat(["0", "0"])).Take(2).ToArray();
        var ver = (int.TryParse(parts[0], out var a) ? a : 0, int.TryParse(parts[1], out var b) ? b : 0);
        if (ver.CompareTo((26, 0)) >= 0) return 88;
        if (ver.CompareTo((24, 2)) >= 0) return 80;
        if (ver.CompareTo((20, 99)) >= 0) return 60;
        return 32;
    }

    public void ClearPlaylist()
    {
        ItemSize();   // remember the layout before the evidence is gone
        foreach (var i in PlaylistIndexes()) Events[i].Data = [];
    }

    public void SetClips(IEnumerable<FlpClip> clips)
    {
        var size = ItemSize();
        using var ms = new MemoryStream();
        var n = 0;
        foreach (var c in clips.OrderBy(c => c.Position).ThenBy(c => c.Track))
        {
            n++;
            if (c.Track is < 1 or > 500) throw new FlpException("playlist tracks are 1-500");
            var item = new byte[size];
            var s = item.AsSpan();
            BinaryPrimitives.WriteUInt32LittleEndian(s, (uint)c.Position);
            BinaryPrimitives.WriteUInt16LittleEndian(s[4..], PatternBase);
            BinaryPrimitives.WriteUInt16LittleEndian(s[6..], (ushort)(PatternBase + c.Pattern));
            BinaryPrimitives.WriteUInt32LittleEndian(s[8..], (uint)c.Length);
            BinaryPrimitives.WriteUInt16LittleEndian(s[12..], (ushort)(500 - c.Track));
            BinaryPrimitives.WriteUInt16LittleEndian(s[14..], 0);
            s[16] = 120; s[17] = 0;
            BinaryPrimitives.WriteUInt16LittleEndian(s[18..], 64);
            s[20] = 64; s[21] = 100; s[22] = 128; s[23] = 128;
            if (size == 32)
            {
                BinaryPrimitives.WriteSingleLittleEndian(s[24..], -1f);
                BinaryPrimitives.WriteSingleLittleEndian(s[28..], -1f);
            }
            else
            {
                // FL 21+: offsets -1 ("whole pattern"), a running clip number, 24 zero bytes, then a version tail.
                s.Slice(24, 8).Fill(0xFF);
                BinaryPrimitives.WriteUInt32LittleEndian(s[32..], (uint)n);
                if (size == 80) Fl24Tail.CopyTo(s[60..]);
                else if (size == 88) Fl26Tail.CopyTo(s[60..]);
            }
            ms.Write(item);
        }
        Events[PlaylistIndex()].Data = ms.ToArray();
    }

    public List<FlpClip> Clips()
    {
        var d = Events[PlaylistIndex()].Data;
        var size = ItemSize();
        var output = new List<FlpClip>();
        for (var i = 0; i + size <= d.Length; i += size)
        {
            var s = d.AsSpan(i);
            var pos = (int)BinaryPrimitives.ReadUInt32LittleEndian(s);
            var idx = BinaryPrimitives.ReadUInt16LittleEndian(s[6..]);
            var len = (int)BinaryPrimitives.ReadUInt32LittleEndian(s[8..]);
            var rv = BinaryPrimitives.ReadUInt16LittleEndian(s[12..]);
            if (idx > PatternBase) output.Add(new FlpClip(idx - PatternBase, 500 - rv, pos, len));
        }
        return output;
    }

    /// Removes playlist time markers (an end or loop marker would stretch the render).
    public void ClearMarkers()
    {
        var keep = new List<FlpEvent>();
        var skip = false;
        foreach (var e in Events)
        {
            if (e.Id == MarkerPos) { skip = true; continue; }
            if (skip && e.Id is MarkerName or MarkerNum or MarkerDen) continue;
            skip = false;
            keep.Add(e);
        }
        Events = keep;
    }

    public void ClearTrackNames() => Events.RemoveAll(e => e.Id == TrackName);

    /// Names a playlist track (1-based). Older projects without per-track events are skipped.
    public void SetTrackName(int track, string name)
    {
        var seen = 0;
        for (var i = 0; i < Events.Count; i++)
        {
            if (Events[i].Id != TrackData) continue;
            if (++seen != track) continue;
            if (i + 1 < Events.Count && Events[i + 1].Id == TrackName) Events[i + 1].Data = ToUtf16(name);
            else Events.Insert(i + 1, new FlpEvent(TrackName, ToUtf16(name)));
            return;
        }
    }
}
