#nullable enable
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The pictures of the Details tab's thumbnails, read only when a thumbnail comes into view: a few at a time, the newest
/// request first (what is on screen now, not what was scrolled past), decoded off the screen's thread at the size shown, and
/// the last ones kept. Used from the window's thread only.
/// </summary>
internal sealed class DetailThumbnails
{
    internal const int Kept = 200;      // at most about half a megabyte each
    private const int AtOnce = 4;
    private const int Waiting = 400;    // several screens of the smallest size on the largest monitor; older requests were scrolled past
    internal const string NoDrawing = "No drawing", Unread = "Could not be read";

    private readonly Func<string, Task<byte[]?>> _loadArt;
    private readonly Dictionary<(string Number, int Width), LinkedListNode<((string Number, int Width) Key, BitmapSource? Picture, string Note)>> _ready = new();
    private readonly LinkedList<((string Number, int Width) Key, BitmapSource? Picture, string Note)> _byUse = new();
    private readonly List<((string Number, int Width) Key, Action Ready)> _waiting = new();
    private int _loading;
    private int _generation;

    internal DetailThumbnails(Func<string, Task<byte[]?>> loadArt) => _loadArt = loadArt;

    /// <summary>The drawings may have changed: read them again.</summary>
    internal void Clear()
    {
        _generation++;
        _ready.Clear();
        _byUse.Clear();
        _waiting.Clear();
    }

    /// <summary>Row 10472 W2 item 4 (Tools > Refresh went): the pictures that could not be read are asked for again when next shown; the
    /// ones read are kept. Returns how many were forgotten.</summary>
    internal int ForgetUnread()
    {
        var unread = _byUse.Where(x => x.Note == Unread).ToList();
        foreach (var item in unread)
        {
            _ready.Remove(item.Key);
            _byUse.Remove(item);
        }

        return unread.Count;
    }

    /// <summary>The picture if it is here, or null with a note that says why not: still loading, no drawing, or it could not be
    /// read (kept until <see cref="ForgetUnread"/> - the window's minute - so a lost connection is not asked again by every tile at once).
    /// Ready is called when it has come.</summary>
    internal BitmapSource? Get(string number, int width, Action ready, out string note)
    {
        if (_ready.TryGetValue((number, width), out var node))
        {
            _byUse.Remove(node);
            _byUse.AddFirst(node);
            note = node.Value.Note;
            return node.Value.Picture;
        }

        note = "Loading…";
        _waiting.RemoveAll(x => x.Key == (number, width));
        _waiting.Add(((number, width), ready));
        if (_waiting.Count > Waiting) _waiting.RemoveAt(0);
        while (_loading < AtOnce && _waiting.Count > 0) _ = LoadNewestAsync();
        return null;
    }

    private async Task LoadNewestAsync()
    {
        _loading++;
        try
        {
            while (_waiting.Count > 0)
            {
                var (key, ready) = _waiting[^1];
                _waiting.RemoveAt(_waiting.Count - 1);
                var generation = _generation;
                BitmapSource? picture = null;
                var note = NoDrawing;
                try { picture = await Task.Run(async () => SheetComposerWindow.DecodeArt(await _loadArt(key.Number), key.Width)); }
                catch (Exception ex) { note = Unread; Serilog.Log.Warning(ex, "Standard Details: the thumbnail of {Number} could not be read.", key.Number); }
                if (picture is not null) note = "";
                if (generation != _generation) continue;
                if (!_ready.ContainsKey(key)) _ready[key] = _byUse.AddFirst((key, picture, note));
                if (_byUse.Count > Kept)
                {
                    _ready.Remove(_byUse.Last!.Value.Key);
                    _byUse.RemoveLast();
                }

                ready();
            }
        }
        finally { _loading--; }
    }
}

/// <summary>One thumbnail: its picture is asked for when the list first shows it, which is when it is bound.</summary>
internal sealed class ThumbnailTile : INotifyPropertyChanged
{
    private readonly DetailThumbnails _pictures;
    private readonly Func<int> _width;
    private bool _isSelected;

    internal ThumbnailTile(object row, string number, string title, DetailThumbnails pictures, Func<int> width)
        => (Row, Number, Title, _pictures, _width) = (row, number, title, pictures, width);

    public event PropertyChangedEventHandler? PropertyChanged;

    public object Row { get; }

    public string Number { get; }

    public string Title { get; }

    public string Note { get; private set; } = "";

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; Changed(nameof(IsSelected)); }
    }

    public BitmapSource? Picture
    {
        get
        {
            var picture = _pictures.Get(Number, _width(), () => Changed(nameof(Picture)), out var note);
            if (note != Note) { Note = note; Changed(nameof(Note)); }
            return picture;
        }
    }

    private void Changed(string property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}

/// <summary>How this user last looked at the Details tab, kept beside the app's other window states
/// (FileSync.FileSyncWindowState), and this person's sheet groups. A view choice not kept costs one click and is not shown; a sheet
/// group not written is said, and a file that cannot be read is kept aside, never overwritten.</summary>
internal sealed class StandardDetailsView
{
    internal const double SmallestTile = 140, LargestTile = 420;

    /// <summary>The thumbnails in the right pane (true) or one detail (false). True for whoever has no view file yet (Griffin 2.2: Thumbnails
    /// is the default); a file keeps what it holds, so a choice already saved is never overridden by the new default.</summary>
    public bool Thumbnails { get; set; } = true;

    public double TileWidth { get; set; } = 220;

    /// <summary>Build 1 (#156970): this person's named sheet groups, each the sheets as they were when it was saved, in pick order.
    /// Kept here, in this user's own view file (no new table): a group is not shared with anyone else.</summary>
    public Dictionary<string, List<SheetGroupEntry>> SheetGroups { get; set; } = new();

    /// <summary>Where it is kept; a test points it elsewhere.</summary>
    internal static string StatePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KorOperations", "standard-details-view.json");

    internal static StandardDetailsView Load()
    {
        try
        {
            var view = File.Exists(StatePath) ? JsonSerializer.Deserialize<StandardDetailsView>(File.ReadAllText(StatePath)) ?? new() : new();
            view.TileWidth = Math.Clamp(view.TileWidth, SmallestTile, LargestTile);
            return view;
        }
        catch (Exception ex)
        {
            // The file now also holds sheet groups (review 5648): one that cannot be read is kept aside, not overwritten by the next save.
            Serilog.Log.Warning(ex, "Standard Details: {Path} could not be read; kept aside as .unreadable", StatePath);
            try { File.Copy(StatePath, StatePath + ".unreadable-" + DateTime.Now.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture), overwrite: true); }
            catch (Exception copy) { Serilog.Log.Warning(copy, "Standard Details: {Path} could not be kept aside", StatePath); }
            return new();
        }
    }

    /// <returns>False when the file could not be written (logged); the sheet groups say so, the view choice does not.</returns>
    internal bool Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            File.WriteAllText(StatePath, JsonSerializer.Serialize(this));
            return true;
        }
        catch (Exception ex)
        {
            Serilog.Log.Warning(ex, "Standard Details: {Path} was not written.", StatePath);
            return false;
        }
    }
}
