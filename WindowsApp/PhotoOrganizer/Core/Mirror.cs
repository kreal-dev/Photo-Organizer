using System.Text;

namespace PhotoOrganizer.Core;

/// <summary>
/// "Сделать как в образце": one of the library's folders (the reference, sorted as it should be) is not touched, and
/// another (the target, a second copy of the archive on another drive) is made the same. A file is the same one on both
/// when it has the same name and size. On the target:
/// - a file the reference has at another place is moved to the reference's folder for it;
/// - a file of the reference the target lacks is copied there, into the same folder;
/// - a file the reference does not have that is a copy of one of the library's files — exact, or a lesser version of
///   the same picture (the reference got rid of it) — goes to the Recycle Bin, when what it is a copy of stays;
/// - any other file only the target has stays where it is.
/// The scan must have found the exact copies and the copy sets (SimilarCopies) first. As on the Mac (POMirror).
/// </summary>
public sealed class Mirror
{
    public string Reference { get; }
    public string Target { get; }
    /// <summary>Files of the target to move within it, each to FolderFor (relative to the target, with "/").</summary>
    public List<PhotoItem> Moves { get; } = [];
    /// <summary>Files of the reference to copy into the target, each to FolderFor.</summary>
    public List<PhotoItem> Copies { get; } = [];
    /// <summary>Files of the target to take to the Recycle Bin.</summary>
    public List<PhotoItem> Trash { get; } = [];
    /// <summary>Files only the target has, which stay.</summary>
    public List<PhotoItem> Kept { get; } = [];
    /// <summary>Files already where the reference has them.</summary>
    public int InPlace { get; private set; }

    readonly Dictionary<PhotoItem, string> _folders = [];

    static string Key(string path) => path.Normalize(NormalizationForm.FormC).ToLowerInvariant();
    static string NameSize(PhotoItem item) => $"{Key(item.Name)}\u001f{item.FileSize}";
    static bool SameRoot(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    public Mirror(IEnumerable<PhotoItem> items, string reference, string target)
    {
        Reference = reference;
        Target = target;
        var mine = new List<PhotoItem>();
        var theirs = new List<PhotoItem>();
        foreach (var item in items)
        {
            if (SameRoot(item.Root, reference)) mine.Add(item);
            else if (SameRoot(item.Root, target)) theirs.Add(item);
        }
        // The target's files by their place, and by their name and size (several when the target has copies of one).
        var byPlace = new Dictionary<string, PhotoItem>();
        var byName = new Dictionary<string, List<PhotoItem>>();
        foreach (var item in theirs)
        {
            byPlace[Key(item.RelativePath)] = item;
            if (!byName.TryGetValue(NameSize(item), out var list)) byName[NameSize(item)] = list = [];
            list.Add(item);
        }
        var claimed = new HashSet<PhotoItem>(ReferenceEqualityComparer.Instance);
        var referenceItems = new HashSet<PhotoItem>(mine, ReferenceEqualityComparer.Instance);
        var targetItems = new HashSet<PhotoItem>(theirs, ReferenceEqualityComparer.Instance);
        var unplaced = new List<PhotoItem>();
        // First every file already at its place, so that none of them is taken for another one moved.
        foreach (var item in mine)
        {
            if (byPlace.TryGetValue(Key(item.RelativePath), out var there) && there.FileSize == item.FileSize && claimed.Add(there)) InPlace++;
            else unplaced.Add(item);
        }
        foreach (var item in unplaced)
        {
            var match = byName.TryGetValue(NameSize(item), out var candidates) ? candidates.FirstOrDefault(c => !claimed.Contains(c)) : null;
            if (match != null)
            {
                claimed.Add(match);
                _folders[match] = item.CurrentFolder;
                // Already in the folder the reference has it in (another letter case): nothing to do.
                if (Key(match.CurrentFolder) == Key(item.CurrentFolder)) InPlace++;
                else Moves.Add(match);
            }
            else
            {
                _folders[item] = item.CurrentFolder;
                Copies.Add(item);
            }
        }
        // What is left of the target: copies of the library's files go, when what they are copies of stays (a file of
        // the reference, which the target will have, or a file of the target that does not go itself).
        var left = theirs.Where(i => !claimed.Contains(i)).ToList();
        var going = new HashSet<PhotoItem>(ReferenceEqualityComparer.Instance);
        for (bool more = true; more;)
        {
            more = false;
            foreach (var item in left)
            {
                if (going.Contains(item)) continue;
                var keepers = new List<PhotoItem>();
                if (item.DuplicateOf != null) keepers.Add(item.DuplicateOf);
                if (item.BetterCopy != null) keepers.Add(item.BetterCopy);
                // The original of exact copies, when one of them is the reference's: the reference's goes over.
                keepers.AddRange((item.Duplicates ?? []).Where(referenceItems.Contains));
                if (keepers.Any(k => k != item && !going.Contains(k) && (referenceItems.Contains(k) || targetItems.Contains(k))))
                {
                    going.Add(item);
                    more = true;
                }
            }
        }
        foreach (var item in left) (going.Contains(item) ? Trash : Kept).Add(item);
    }

    /// <summary>The folder (relative to the target, with "/") an item of Moves or Copies goes into.</summary>
    public string FolderFor(PhotoItem item) => _folders.TryGetValue(item, out string? folder) ? folder : "";
}
