using System.Collections.Concurrent;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>
/// Respects words that the user writes wrong on purpose. A word is skipped in one document when the user says "ignore", or
/// when a hint for it was on show, was not taken, and the user then typed the same word again.
/// </summary>
public sealed class SkipTracker(TimeProvider? clock = null)
{
    private static readonly TimeSpan OnShow = TimeSpan.FromSeconds(5);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private sealed class Doc
    {
        public DateTimeOffset Used;
        public readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase), Wanted = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, (DateTimeOffset First, int Count)> Seen = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, Dictionary<string, int>> Places = new(StringComparer.OrdinalIgnoreCase);
    }
    private readonly ConcurrentDictionary<string, Doc> _docs = new();

    private Doc Of(string id)
    {
        if (_docs.Count > 300) foreach (var old in _docs.OrderBy(d => d.Value.Used).Take(100)) _docs.TryRemove(old.Key, out _);
        var doc = _docs.GetOrAdd(id, _ => new Doc()); doc.Used = _clock.GetUtcNow(); return doc;
    }
    private static string Key(Issue i) => i.Kind == IssueKind.Spelling ? i.Original : i.Rule + "|" + i.Original;

    public void Ignore(string doc, string original, string rule, bool spelling) { var d = Of(doc); lock (d) { var k = spelling ? original : rule + "|" + original; d.Skipped.Add(k); d.Wanted.Remove(k); } }

    /// <summary>"Show again" in the panel. The word is then no longer skipped automatically either.</summary>
    public void Restore(string doc, string? key = null)
    {
        var d = Of(doc);
        lock (d) { foreach (var k in key is null ? d.Skipped.ToList() : [key]) { d.Skipped.Remove(k); d.Wanted.Add(k); } }
    }

    /// <summary>Is this left as it is in the document? Asking changes nothing.</summary>
    public bool IsSkipped(string doc, Issue i) { if (!_docs.TryGetValue(doc, out var d)) return false; lock (d) return d.Skipped.Contains(Key(i)); }

    /// <param name="scope">The part of the document that was checked (a paragraph); "" = all of it.</param>
    public (List<Issue> Show, List<string> Skipped) Filter(string doc, string scope, IReadOnlyList<Issue> issues)
    {
        var d = Of(doc); var now = _clock.GetUtcNow();
        lock (d)
        {
            foreach (var place in d.Places.Values) place.Remove(scope);
            foreach (var group in issues.Where(i => i.Kind == IssueKind.Spelling).GroupBy(Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!d.Places.TryGetValue(group.Key, out var places)) d.Places[group.Key] = places = [];
                places[scope] = group.Count(); var total = places.Values.Sum();
                if (!d.Seen.TryGetValue(group.Key, out var seen)) d.Seen[group.Key] = (now, total);
                else if (total > seen.Count) { if (now - seen.First >= OnShow && !d.Wanted.Contains(group.Key)) d.Skipped.Add(group.Key); else d.Seen[group.Key] = (seen.First, total); }
                else if (total < seen.Count) d.Seen[group.Key] = (seen.First, total);
            }
            var show = issues.Where(i => !d.Skipped.Contains(Key(i))).ToList();
            return (show, issues.Where(i => d.Skipped.Contains(Key(i))).Select(Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }
}
