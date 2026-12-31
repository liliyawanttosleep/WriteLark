using System.Windows;
using WriteLark.Core;

namespace WriteLark.App.Desktop;

/// <summary>The text of a field at one moment. Map: where each character is in the program's own counting.</summary>
public sealed record Snapshot(string Text, int Caret, int Selected, int[]? Map = null);

/// <summary>A text field of another program. All members are called on the watcher's thread only; screen positions are real pixels.</summary>
public interface ITarget : IDisposable
{
    nint Window { get; }
    string App { get; }
    string DocId { get; }
    /// <summary>The visible part of the field.</summary>
    Rect Bounds { get; }
    /// <summary>Changes whenever the text, the caret or the scroll position changed. Null = the field is gone.</summary>
    string? Peek();
    /// <summary>Null = busy at the moment.</summary>
    Snapshot? Read();
    /// <summary>One rectangle per line; empty when out of sight.</summary>
    IReadOnlyList<Rect> Rects(Snapshot s, int start, int length);
    bool Apply(Snapshot s, IReadOnlyList<Edit> edits);
    bool Insert(Snapshot s, string text);
    /// <summary>Everything for the panel: the selected text, else the whole text if it is not too long, else what is visible.</summary>
    Snapshot? ReadForPanel();
    /// <summary>The same text where it is now, or null if it is not there any more.</summary>
    Snapshot? Again(Snapshot s) => s;
    (string Font, double Size) FontAtCaret();
}
