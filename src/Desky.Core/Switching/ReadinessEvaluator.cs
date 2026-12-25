using Desky.Core.FileSystem;
using Desky.Core.Layout;

namespace Desky.Core.Switching;

public enum Readiness
{
    /// <summary>Explorer still shows the old folder, or nothing yet.</summary>
    NotReady,
    /// <summary>The destination is showing, but some files are not listed yet or some old ones are still there.</summary>
    Partial,
    /// <summary>
    /// The right names are showing, but the shell still reports the old directory and both folders contain the same names,
    /// so old and new can't be told apart. Accepted only after a grace period.
    /// </summary>
    Ambiguous,
    Ready,
}

/// <summary>
/// Decides whether Explorer has loaded the destination desktop by comparing what it shows with what is in the folder.
/// Shell namespace objects cache the desktop path per process, so directory paths alone are not trusted: names decide,
/// and paths only break ties.
/// </summary>
public static class ReadinessEvaluator
{
    public static Readiness Evaluate(
        DesktopSnapshot snapshot, IReadOnlyList<DirectoryEntryInfo> source, IReadOnlyList<DirectoryEntryInfo> destination, string sourceRoot, string destinationRoot)
    {
        static HashSet<string> Names(IEnumerable<string> names) => new(names, StringComparer.OrdinalIgnoreCase);

        var files = snapshot.Items.Where(i => i.Key.Kind == ItemKind.Profile).ToList();
        var shown = Names(files.Select(i => i.Key.Value));
        var expected = Names(destination.Where(e => !e.IsHidden).Select(e => e.Name));
        var known = Names(destination.Select(e => e.Name));
        var old = Names(source.Select(e => e.Name));

        // Something that is only in the new folder proves that Explorer shows it, whatever the shell reports as the path.
        var arrived = shown.Any(n => known.Contains(n) && !old.Contains(n));
        if (shown.Any(n => !known.Contains(n) && old.Contains(n))) return arrived ? Readiness.Partial : Readiness.NotReady;

        var pathsAreOld = !PathRules.AreSame(sourceRoot, destinationRoot) && files.Any(i => PathRules.AreSame(i.ParentPath, sourceRoot));
        var missing = expected.Count(n => !shown.Contains(n));
        if (missing > 0)
            return arrived || (!pathsAreOld && (snapshot.IconsHidden || shown.Any(known.Contains))) ? Readiness.Partial : Readiness.NotReady;

        if (!pathsAreOld) return Readiness.Ready;
        // Every expected file is showing. If one of them is not in the old folder, this must be the new one.
        return expected.Any(n => !old.Contains(n)) ? Readiness.Ready : Readiness.Ambiguous;
    }
}
