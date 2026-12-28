using System.Text.RegularExpressions;

namespace Deskswap.Core;

/// <summary>Tells which app a saved or open window belongs to, across restarts and updates of the app (design §5.3).</summary>
internal static partial class RestoreIdentity
{
    /// <summary>Compares app keys and paths.</summary>
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>
    /// Gets the app a window belongs to, equal for two versions of an app that updates into a versioned folder. An app
    /// id that is a path (an app without an AppUserModelID, or with one that can't be read, such as Slack's) is treated
    /// as the executable's path is.
    /// </summary>
    /// <param name="fingerprint">The window's fingerprint.</param>
    /// <returns>The key, or <see langword="null"/> if neither the app id nor the path is known.</returns>
    public static string? AppKey(WindowFingerprint fingerprint)
    {
        string? id = AppId(fingerprint);
        if (id is null)
        {
            return null;
        }

        int file = id.LastIndexOf('\\');
        return file < 0 ? id : Version().Replace(id[..file], "*") + id[file..];
    }

    /// <summary>Gets the app id as it was read: the AppUserModelID, else the executable's path.</summary>
    /// <param name="fingerprint">The window's fingerprint.</param>
    /// <returns>The id, or <see langword="null"/> if unknown.</returns>
    public static string? AppId(WindowFingerprint fingerprint) =>
        !string.IsNullOrEmpty(fingerprint.AppId) ? fingerprint.AppId
        : !string.IsNullOrEmpty(fingerprint.ExePath) ? fingerprint.ExePath
        : null;

    /// <summary>
    /// Gets a value indicating whether a key is the frame host's, which every Store app shares: it says nothing about
    /// which app the window is.
    /// </summary>
    /// <param name="appKey">The key.</param>
    /// <returns><see langword="true"/> for the frame host.</returns>
    public static bool IsFrameHost(string appKey) => appKey.EndsWith(@"\ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// A version in a folder name: two or more numbers with dots, and a pre-release tag. <c>app-4.41.105</c>,
    /// <c>Name_1.2.3.0_x64__hash</c>, <c>2.0.0-beta3</c>.
    /// </summary>
    [GeneratedRegex(@"\d+(?:\.\d+)+(?:-(?:alpha|beta|rc|pre|preview|dev|canary|nightly)[.\d]*)?", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex Version();
}

/// <summary>Compares window titles word by word (m4-plan §2.1.1).</summary>
internal static class RestoreTitles
{
    /// <summary>Splits a title into its words: runs of letters and digits, whatever their case.</summary>
    /// <param name="title">The title.</param>
    /// <returns>The words, without repeats.</returns>
    public static HashSet<string> Words(string? title)
    {
        var words = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int start = -1;
        for (int i = 0; i <= (title?.Length ?? 0); i++)
        {
            if (i < title?.Length && char.IsLetterOrDigit(title[i]))
            {
                start = start < 0 ? i : start;
            }
            else if (start >= 0)
            {
                words.Add(title![start..i]);
                start = -1;
            }
        }

        return words;
    }

    /// <summary>
    /// Finds the words that say nothing about which window it is: those in every title of the app's saved windows
    /// (" - Google Chrome"), or, when there is only one title to compare, in every saved and open one.
    /// </summary>
    /// <param name="saved">The titles of the app's saved windows.</param>
    /// <param name="open">The titles of its open windows.</param>
    /// <returns>The words to ignore.</returns>
    public static HashSet<string> Shared(IEnumerable<string?> saved, IEnumerable<string?> open)
    {
        var savedTitles = saved.Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal).ToList();
        var shared = InEvery(savedTitles);
        shared.UnionWith(InEvery([.. savedTitles.Concat(open.Where(t => !string.IsNullOrEmpty(t))).Distinct(StringComparer.Ordinal)]));
        return shared;
    }

    /// <summary>
    /// Compares two titles' words: 0 for nothing in common to 10 for the same words. Whole tenths, so that nearly equal
    /// titles tie and the documented order decides, rather than a stray word.
    /// </summary>
    /// <param name="a">One title's words.</param>
    /// <param name="b">The other's.</param>
    /// <param name="ignored">The words to leave out (<see cref="Shared"/>).</param>
    /// <returns>The overlap, in tenths.</returns>
    public static int Overlap(HashSet<string> a, HashSet<string> b, HashSet<string> ignored)
    {
        int countA = a.Count(w => !ignored.Contains(w));
        int countB = b.Count(w => !ignored.Contains(w));
        int common = a.Count(w => !ignored.Contains(w) && b.Contains(w));
        return common == 0 ? 0 : Math.Max(1, ((20 * common) + ((countA + countB) / 2)) / (countA + countB));
    }

    private static HashSet<string> InEvery(List<string?> titles)
    {
        if (titles.Count < 2)
        {
            return new HashSet<string>(StringComparer.OrdinalIgnoreCase); // One title: no telling its own words from the app's.
        }

        var words = Words(titles[0]);
        foreach (string? title in titles.Skip(1))
        {
            words.IntersectWith(Words(title));
        }

        return words;
    }
}
