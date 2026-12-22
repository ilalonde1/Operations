#nullable enable
using System;
using System.Collections.Generic;

namespace Kor.Operations.StandardDetails;

/// <summary>What every Details browser of one Standard Details window shares (row 10472, W2 item 0): the ticks, and the saved view
/// (Thumbnails or Individual, the thumbnail size and this person's sheet groups, one file with one writer). The composer's Find details is
/// handed the window's session rather than a new one, so a tick in either is a tick in both.</summary>
internal sealed class DetailsBrowserSession
{
    internal DetailPicks Picks { get; } = new();

    internal StandardDetailsView View { get; set; } = new();

    /// <summary>Row 10472 W4: reads the details' subject groups (the window's catalogue); null = no groups (the list is not grouped).</summary>
    internal Func<System.Threading.Tasks.Task<IReadOnlyList<DetailGroupMembership>>>? LoadGroups { get; set; }

    /// <summary>The groups as last read, shared by every browser of the window; null until read, or after <see cref="ForgetGroups"/>.</summary>
    internal IReadOnlyList<DetailGroupMembership>? Groups { get; private set; }

    /// <summary>The groups, read once (and again after <see cref="ForgetGroups"/>). A read that fails leaves them unread (the list is not
    /// grouped this time) and is tried at the next read of the list.</summary>
    internal async System.Threading.Tasks.Task<IReadOnlyList<DetailGroupMembership>?> GroupsAsync()
    {
        if (Groups is null && LoadGroups is { } load)
        {
            try { Groups = await load(); }
            catch (Exception ex) { Serilog.Log.Warning(ex, "Standard Details: the detail groups were not read; the list is shown without them."); }
        }

        return Groups;
    }

    /// <summary>The catalogue moved (a publish, a decision, a migration): the groups are read again with the list.</summary>
    internal void ForgetGroups() => Groups = null;
}

/// <summary>A detail in a subject group (db 212 detail.vw_DetailGroup; Griffin 2.1). A detail may be in several groups, or in none.</summary>
internal sealed record DetailGroupMembership(string DetailNumber, string GroupName, int SortOrder);

/// <summary>The Details list's top heading: a discipline (Griffin 2.1: "Retain the existing primary categories").</summary>
internal sealed record ListSection(string Discipline, int Details)
{
    public override string ToString() => Details == 1 ? $"{Discipline}  ·  1 detail" : $"{Discipline}  ·  {Details} details";
}

/// <summary>A subject group under a discipline, the heading that opens and closes. Its <see cref="Key"/> keeps it open or closed by
/// discipline and name (Slabs under Concrete is not Slabs under General).</summary>
internal sealed record ListSubgroup(string Discipline, string Name, int SortOrder)
{
    /// <summary>Where a detail in no group is listed, last under its discipline: every detail stays in the list (Griffin 2.1).</summary>
    internal const string Other = "Other details";

    internal string Key => $"{Discipline} / {Name}";

    /// <summary>Over the first group of a discipline only: the discipline's heading ("Concrete  ·  314 details"), drawn above that group's
    /// own header; null on every other group.</summary>
    public string? SectionHeading { get; init; }

    public override string ToString() => Name;
}

/// <summary>
/// Tick and go (Jim, 16 Dec): what a person has ticked, in the order ticked (<see cref="PickList{T}"/>), with word of each change for
/// every browser showing it (<see cref="Changed"/>), and of a tick a person made (<see cref="Ticked"/>) for the window that acts on it.
/// The window's own bookkeeping (a pick no longer listed, a sheet group picked) changes the picks without being a tick.
/// </summary>
internal sealed class DetailPicks
{
    private readonly PickList<DocumentRow> _list = new();

    /// <summary>The picks changed for this number, or for every number (null): a browser showing it reads its box again.</summary>
    internal event Action<string?>? Changed;

    /// <summary>A person ticked (true) or unticked (false) this row in a browser.</summary>
    internal event Action<DocumentRow, bool>? Ticked;

    internal int Count => _list.Count;

    internal IEnumerable<DocumentRow> InOrder => _list.InOrder;

    internal bool Contains(string number) => _list.Contains(number);

    internal void Set(string number, DocumentRow row, bool on)
    {
        _list.Set(number, row, on);
        Changed?.Invoke(number);
    }

    /// <summary>The list was read again: keep what it says now, in the same place. Nothing is ticked or unticked.</summary>
    internal void Refresh(string number, DocumentRow row) => _list.Refresh(number, row);

    internal void Clear()
    {
        _list.Clear();
        Changed?.Invoke(null);
    }

    /// <summary>A person's tick on a row's box.</summary>
    internal void Tick(DocumentRow row, bool on)
    {
        Set(row.DetailNumber, row, on);
        Ticked?.Invoke(row, on);
    }
}

/// <summary>One line of the catalogue list: a detail, a sheet, a part, or an old document record.</summary>
internal sealed class DocumentRow : System.ComponentModel.INotifyPropertyChanged
{
    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The picks a detail or sheet can join; null for a part or an old document record.</summary>
    internal DetailPicks? Picks { get; set; }

    public bool IsPicked
    {
        get => Picks?.Contains(DetailNumber) == true;
        set
        {
            if (Picks is null || value == IsPicked) return;
            Picks.Tick(this, value);
            PickChanged();
        }
    }

    internal void PickChanged() => PropertyChanged?.Invoke(this, new(nameof(IsPicked)));

    public long DocumentId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string DetailNumber { get; set; } = string.Empty;
    public string GroupName { get; set; } = "Ungrouped";
    public string CurrentOfficialText { get; set; } = "None";
    public string LatestStatusText { get; set; } = "None";
    public string StatusLabel { get; set; } = "";
    public string RightSubtitle { get; set; } = "";
    public string Kind { get; set; } = string.Empty;
    // Carried so Edit can show the current discipline. GroupName holds it too, but only as a
    // display bucket — it reads "Ungrouped" when the discipline is null, and in sheets mode it
    // is the sheet collection instead. Editing off that would write the wrong value.
    public string Discipline { get; set; } = string.Empty;
    public bool IsSheet { get; set; }
    public bool ShowsStatus { get; set; }
    public string NotReadyText { get; set; } = string.Empty;
    public string CapturedDay { get; set; } = string.Empty;
    /// <summary>Under a thumbnail: the status for whoever decides (Approved, Pending, On hold, Rejected), else what an engineer reads.</summary>
    public string TileNote => ShowsStatus ? StatusLabel switch { "Held" => "On hold", var label => label } : NotReadyText;
    // What the list's first two columns show. A sheet's catalogue title is "<sheet number> <name>" (db 153);
    // its list row shows the sheet number and the name - the KOR-D number stays the row's identity (preview,
    // details on the sheet, jump) and is in the subtitle. Everything else shows its number and title.
    public string ListId => IsSheet && Title.IndexOf(' ') > 0 ? Title[..Title.IndexOf(' ')] : DetailNumber;
    public string ListTitle => IsSheet && Title.IndexOf(' ') > 0 ? Title[(Title.IndexOf(' ') + 1)..] : Title;
    public string ViewGroup { get; set; } = string.Empty;
    public bool IsDetail { get; set; }
    public bool IsPart { get; set; }
    public string FamilyName { get; set; } = string.Empty;
    public string TypeName { get; set; } = string.Empty;

    /// <summary>The discipline heading the row is listed under (Details tab, row 10472 W4); null where the list is not in sections.</summary>
    public ListSection? Section { get; set; }

    /// <summary>The subject group the row is listed in; null where the list is not in sections.</summary>
    public ListSubgroup? Subgroup { get; set; }

    /// <summary>The same detail listed again, in another group (a detail is listed once in every group it is in): a row of its own, so it is
    /// selected and shown on its own, and the same detail in everything else (the tick reads the picks by number).</summary>
    internal DocumentRow ListedIn(ListSection section, ListSubgroup subgroup)
    {
        var copy = (DocumentRow)MemberwiseClone();
        copy.PropertyChanged = null; // the copy's bindings are its own
        copy.Section = section;
        copy.Subgroup = subgroup;
        return copy;
    }
}
