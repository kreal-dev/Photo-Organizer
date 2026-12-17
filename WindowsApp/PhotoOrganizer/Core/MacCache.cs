using System.Text;

namespace PhotoOrganizer.Core;

/// <summary>
/// What the Mac app knows of a library: what it recognised in each file (analysis.plist) and what it read from it
/// (Scans\*.plist, one per folder). A file is the same one on both systems when it has the same name and size.
/// The Mac app keeps them in ~/Library/Application Support/Photo Organizer: copied into this app's folder
/// (%APPDATA%\Photo Organizer, "Scans" is "scans" here) or onto the library's disk, at Library\Application
/// Support\Photo Organizer or Users\&lt;name&gt;\Library\Application Support\Photo Organizer.
/// </summary>
public static class MacCache
{
    /// <summary>A name and a size as both apps compare them: the name in small letters, its accents composed.</summary>
    public static string NameKey(string name, long size) =>
        $"{name.Normalize(NormalizationForm.FormC).ToLowerInvariant()}\u001f{size}";

    public static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    /// <summary>Where the Mac app's data may be for a library under `root`, this app's own folder first.</summary>
    public static IEnumerable<string> Folders(string root)
    {
        yield return AppData.Directory;
        string? drive = null;
        try
        {
            drive = Path.GetPathRoot(Path.GetFullPath(root));
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException)
        {
        }
        if (string.IsNullOrEmpty(drive)) yield break;
        yield return Path.Combine(drive, "Library", "Application Support", "Photo Organizer");
        string[] users = [];
        try
        {
            users = Directory.GetDirectories(Path.Combine(drive, "Users"));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
        foreach (string user in users) yield return Path.Combine(user, "Library", "Application Support", "Photo Organizer");
    }

    /// <summary>
    /// What the Mac app recognised, by name and size (see NameKey). Records without a name (made by Mac builds before
    /// 1.1.3, not yet named) cannot be told apart and are left out. Empty when there is nothing.
    /// </summary>
    public static Dictionary<string, RecognitionStore.Entry> Recognition(string root)
    {
        var found = new Dictionary<string, RecognitionStore.Entry>();
        foreach (string folder in Folders(root))
        {
            string path = Path.Combine(folder, "analysis.plist");
            if (!File.Exists(path)) continue;
            if (BinaryPlist.Read(path) is not Dictionary<string, object?> records) continue;
            foreach (var (_, value) in records)
            {
                if (value is not Dictionary<string, object?> record || record.GetValueOrDefault("name") is not string name ||
                    record.GetValueOrDefault("size") is not long size)
                    continue;
                var entry = Entry(record);
                string key = NameKey(name, size);
                // Two records of one file (two disks the Mac read it on): the fuller one.
                if (!found.TryGetValue(key, out var other) || Fullness(entry) > Fullness(other)) found[key] = entry;
            }
            if (found.Count > 0) break;
        }
        return found;
    }

    static int Fullness(RecognitionStore.Entry e) =>
        (e.Hash != null ? 1 : 0) + (e.Faces != null ? 1 : 0) + (e.Labels != null ? 1 : 0) + (e.Objects != null ? 1 : 0) +
        (e.Nudity != null ? 1 : 0) + (e.Text != null ? 1 : 0);

    static byte[]? Joined(object? value)
    {
        if (value is not List<object?> parts) return null;
        var stream = new MemoryStream();
        foreach (var part in parts) if (part is byte[] bytes) stream.Write(bytes);
        return stream.ToArray();
    }

    static Dictionary<string, float>? Scores(object? value)
    {
        if (value is not Dictionary<string, object?> map) return null;
        var scores = new Dictionary<string, float>(map.Count);
        foreach (var (key, score) in map)
            if (score is double d) scores[key] = (float)d;
            else if (score is float f) scores[key] = f;
            else if (score is long l) scores[key] = l;
        return scores;
    }

    /// <summary>
    /// A Mac record as this app keeps one: "h" the visual hash, "f" one 512-byte face embedding each, "b" a box of four
    /// numbers each, "p" the people, "l" labels, "kv" MobileCLIP vectors (1024 bytes each), "n" nudity scores by model,
    /// "t" the text read in the picture.
    /// </summary>
    static RecognitionStore.Entry Entry(Dictionary<string, object?> record)
    {
        ulong? hash = record.GetValueOrDefault("h") is long h ? unchecked((ulong)h) : null;
        byte[]? faces = Joined(record.GetValueOrDefault("f"));
        float[]? boxes = null;
        if (record.GetValueOrDefault("b") is List<object?> list)
        {
            var flat = new List<float>(list.Count * 4);
            foreach (var box in list)
            {
                if (box is not List<object?> numbers || numbers.Count != 4) continue;
                foreach (var n in numbers) flat.Add(n switch { double d => (float)d, float f => f, long l => l, _ => 0 });
            }
            boxes = flat.ToArray();
        }
        if (faces != null && boxes == null) boxes = [];
        int people = record.GetValueOrDefault("p") is long p ? (int)p : faces != null ? faces.Length / 512 : 0;
        byte[]? objects = Joined(record.GetValueOrDefault("kv"));
        if (objects is { Length: 0 }) objects = null;
        string? text = record.GetValueOrDefault("t") as string;
        return new RecognitionStore.Entry(hash, faces, boxes, people, Scores(record.GetValueOrDefault("l")), objects,
                                          Scores(record.GetValueOrDefault("n")), text);
    }

    /// <summary>What the Mac app read from one file: its size, and its metadata and content hash when it has them.</summary>
    public sealed record ScanRecord(long Size, Metadata? Metadata, string? Hash);

    /// <summary>
    /// The Mac app's scan of this folder: of its scans, the one whose files are here under the same relative paths and
    /// sizes (400 sampled, at least ten and half of those present must be), the most of them. Paths use this system's
    /// separator. Null when none fits.
    /// </summary>
    public static Dictionary<string, ScanRecord>? Scan(string root)
    {
        Dictionary<string, ScanRecord>? best = null;
        int bestMatched = 0;
        foreach (string folder in Folders(root))
        {
            string scans = Path.Combine(folder, "Scans");
            FileInfo[] files;
            try
            {
                files = new DirectoryInfo(scans).GetFiles("*.plist");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                continue;
            }
            foreach (var file in files)
            {
                if (BinaryPlist.Read(file.FullName) is not Dictionary<string, object?> saved ||
                    saved.GetValueOrDefault("files") is not Dictionary<string, object?> records || records.Count < 20)
                    continue;
                int step = Math.Max(1, records.Count / 400), index = 0, sampled = 0, present = 0, matched = 0;
                foreach (var (relative, value) in records)
                {
                    if (index++ % step != 0) continue;
                    sampled++;
                    if (value is Dictionary<string, object?> record && SizeOf(record) is { } size)
                    {
                        try
                        {
                            var info = new FileInfo(Path.Combine(root, relative.Replace('/', Path.DirectorySeparatorChar)));
                            if (info.Exists)
                            {
                                present++;
                                if (info.Length == size) matched++;
                            }
                        }
                        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                        {
                        }
                    }
                    if (sampled >= 400) break;
                }
                if (matched < 10 || matched * 2 < present || matched <= bestMatched) continue;
                bestMatched = matched;
                best = new Dictionary<string, ScanRecord>(records.Count, StringComparer.OrdinalIgnoreCase);
                foreach (var (relative, value) in records)
                    if (value is Dictionary<string, object?> record && SizeOf(record) is { } size)
                        best[relative.Normalize(NormalizationForm.FormC).Replace('/', Path.DirectorySeparatorChar)] =
                            new ScanRecord(size, MetadataOf(record), (record.GetValueOrDefault("hash") as string)?.ToUpperInvariant());
            }
        }
        return best;
    }

    /// <summary>The size in a record's stamp, "size-seconds.nanoseconds".</summary>
    static long? SizeOf(Dictionary<string, object?> record)
    {
        if (record.GetValueOrDefault("stamp") is not string stamp) return null;
        int dash = stamp.IndexOf('-');
        return long.TryParse(dash < 0 ? stamp : stamp[..dash], out long size) ? size : null;
    }

    static double Number(object? value) => value switch { double d => d, float f => f, long l => l, _ => 0 };

    /// <summary>Version 2 records only (as the Mac reads them): older ones are read again.</summary>
    static Metadata? MetadataOf(Dictionary<string, object?> record)
    {
        if (record.GetValueOrDefault("read") is not true || record.GetValueOrDefault("v") is not long version || version < 2) return null;
        var metadata = new Metadata();
        if (record.GetValueOrDefault("size") is List<object?> { Count: 2 } pixels)
        {
            metadata.Width = (int)Number(pixels[0]);
            metadata.Height = (int)Number(pixels[1]);
        }
        metadata.Duration = Number(record.GetValueOrDefault("duration"));
        // The Mac keeps the wall-clock time the camera wrote as read in its own zone: that time again here.
        if (record.GetValueOrDefault("date") is DateTime date)
            metadata.Date = DateTime.SpecifyKind(date.ToLocalTime(), DateTimeKind.Unspecified);
        if (record.GetValueOrDefault("place") is List<object?> { Count: 2 } place)
            (metadata.Latitude, metadata.Longitude) = (Number(place[0]), Number(place[1]));
        return metadata;
    }
}
