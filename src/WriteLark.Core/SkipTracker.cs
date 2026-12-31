using System.Collections.Concurrent;
using WriteLark.Contracts;

namespace WriteLark.Core;

/// <summary>
/// Respects words that the user writes wrong on purpose. A word is skipped in one document when the user says "ignore", or
/// when a hint for it was on show, was not taken, and the user then typed the same word again.
/// </summary>
public sealed class SkipTracker(TimeProvider? clock = null)
{
    private static readonly TimeSpan OnShow = TimeSpan.FromSeconds(5), BeforeSending = TimeSpan.FromSeconds(2);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private sealed class Doc
    {
        public DateTimeOffset Used;
        public readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase), Wanted = new(StringComparer.OrdinalIgnoreCase), Auto = new(StringComparer.OrdinalIgnoreCase);
        public string Gone = ""; public List<string> With = [];
        public readonly Dictionary<string, (DateTimeOffset First, int Count)> Seen = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Texts = [];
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

    /// <summary>Another text, not the old one with a change in it.</summary>
    private static bool Replaced(string old, string now)
    {
        if (old.Length < 4 || old.Length > 4000) return false;
        int a = 0, max = Math.Min(old.Length, now.Length); while (a < max && old[a] == now[a]) a++;
        var b = 0; while (b < max - a && old[^(b + 1)] == now[^(b + 1)]) b++;
        return (a + b) * 3 < old.Length;
    }

    /// <summary>Is this left as it is in the document? Asking changes nothing.</summary>
    public bool IsSkipped(string doc, Issue i) { if (!_docs.TryGetValue(doc, out var d)) return false; lock (d) return d.Skipped.Contains(Key(i)); }

    /// <summary>Any hint about this word was turned down.</summary>
    public bool IsKept(string doc, string word) { if (word.Length == 0 || !_docs.TryGetValue(doc, out var d)) return false; lock (d) return d.Skipped.Any(k => k.Equals(word, StringComparison.OrdinalIgnoreCase) || k.EndsWith("|" + word, StringComparison.OrdinalIgnoreCase)); }

    /// <param name="casual">Only in chat-like text does sending a word as it is mean that it was meant.</param>
    /// <param name="scope">The part of the document that was checked (a paragraph); "" = all of it.</param>
    public (List<Issue> Show, List<string> Skipped) Filter(string doc, string scope, IReadOnlyList<Issue> issues, string text = "", bool casual = true, bool chat = false)
    {
        var d = Of(doc); var now = _clock.GetUtcNow();
        lock (d)
        {
            // A chat message that was sent as it was, or a text that made room for a new one: its hints were seen and not taken.
            if (!chat && d.Gone.Length > 0 && text == d.Gone) { foreach (var w in d.With) { d.Skipped.Remove(w); d.Auto.Remove(w); d.Seen.Remove(w); } d.Gone = ""; }        // it was only deleted and brought back
            // Learners make the same mistake in the next text too. Only friends write small and send it as it is.
            var sent = d.Texts.TryGetValue(scope, out var old) && casual && (chat || text.Length + issues.Count == 0 && char.IsLower(old.TrimStart().FirstOrDefault()) || old.Length < 200 && char.IsLower(old.TrimStart().FirstOrDefault()));
            if (old is not null && Replaced(old, text) && !sent) { foreach (var w in d.Auto) { d.Skipped.Remove(w); d.Seen.Remove(w); } d.Auto.Clear(); foreach (var (word, places) in d.Places) if (places.GetValueOrDefault(scope) > 0) d.Seen.Remove(word); }
            else if (old is not null && old.Length < 500 && Replaced(old, text))
            {
                d.Gone = old; d.With = [];
                foreach (var (word, places) in d.Places) if (places.GetValueOrDefault(scope) > 0 && !d.Wanted.Contains(word) && d.Seen.TryGetValue(word, out var s) && now - s.First >= BeforeSending && d.Skipped.Add(word)) { d.Auto.Add(word); d.With.Add(word); }
            }
            // Typed again, or only found later (a long text is read in turns, a document scrolls, a page is pasted)?
            var typed = text.Length == 0 || d.Texts.TryGetValue(scope, out var before) && before != text && text.Length - before.Length <= 200;
            if (d.Texts.Count > 200) d.Texts.Clear(); d.Texts[scope] = text;
            foreach (var place in d.Places.Values) place.Remove(scope);
            foreach (var group in issues.Where(i => i.Kind == IssueKind.Spelling).GroupBy(Key, StringComparer.OrdinalIgnoreCase))
            {
                if (!d.Places.TryGetValue(group.Key, out var places)) d.Places[group.Key] = places = [];
                places[scope] = group.Count(); var total = places.Values.Sum();
                if (!d.Seen.TryGetValue(group.Key, out var seen)) d.Seen[group.Key] = (now, total);
                else if (total > seen.Count) { if (typed && now - seen.First >= OnShow && !d.Wanted.Contains(group.Key)) { d.Skipped.Add(group.Key); d.Auto.Add(group.Key); } else d.Seen[group.Key] = (seen.First, total); }
                else if (total < seen.Count) d.Seen[group.Key] = (now, total);
            }
            // Deleted: the hint was heeded, so the count begins again.
            if (!sent) foreach (var w in d.Seen.Keys.Where(w => !d.Places.TryGetValue(w, out var p) || p.Values.Sum() == 0).ToList()) d.Seen.Remove(w);
            var show = issues.Where(i => !d.Skipped.Contains(Key(i))).ToList();
            return (show, issues.Where(i => d.Skipped.Contains(Key(i))).Select(Key).Distinct(StringComparer.OrdinalIgnoreCase).ToList());
        }
    }
}
