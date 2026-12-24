#nullable enable
using System;
using System.Collections.ObjectModel;
using System.Collections.Concurrent;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Kor.Operations.App;
using Kor.Operations.Data;
using Microsoft.Extensions.Logging;

namespace Kor.Operations.App.PMTools;

public sealed class WorkloadMeetingPanelViewModel : INotifyPropertyChanged, IDisposable
{
    private static readonly TimeSpan NotesSaveDelay = TimeSpan.FromMilliseconds(800);

    private readonly IWorkloadMeetingStore _store;
    private readonly string _currentUserUpn;
    private readonly ILogger<WorkloadMeetingPanelViewModel> _logger;
    private readonly Dispatcher _dispatcher;
    private readonly object _notesGate = new();
    private readonly CancellationTokenSource _disposeCts = new();

    private WorkloadMeeting? _selectedMeeting;
    private long _meetingSelectionGeneration;
    private string _meetingNotes = string.Empty;
    private bool _isBusy;
    private bool _suppressMeetingNotesSave;
    private int _busyCount;
    private int _notesSaveVersion;
    private Guid? _pendingNotesMeetingId;
    private string? _pendingNotesValue;
    private string _activityText = string.Empty;
    private string? _meetingError;
    // Round 52i: default ON — Jim opens straight into the simple meeting view
    // (priority, notes, % billed, risk); "Show $ Detail" reveals the full grid.
    private bool _isMeetingMode = true;
    private bool _suppressProjectNotesRelay;
    private readonly ConcurrentDictionary<string, int> _projectNotesVersions = new(StringComparer.OrdinalIgnoreCase);

    public WorkloadMeetingPanelViewModel(
        IWorkloadMeetingStore store,
        string currentUserUpn,
        ILogger<WorkloadMeetingPanelViewModel> logger)
        : this(store, currentUserUpn, logger, null)
    {
    }

    /// <param name="dispatcher">Tests: the UI thread's dispatcher (UiThread); else the app's.</param>
    internal WorkloadMeetingPanelViewModel(
        IWorkloadMeetingStore store,
        string currentUserUpn,
        ILogger<WorkloadMeetingPanelViewModel> logger,
        Dispatcher? dispatcher)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _currentUserUpn = currentUserUpn ?? string.Empty;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _dispatcher = dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

        Meetings = new ObservableCollection<WorkloadMeeting>();
        // D10 (row 2451): replaced in one Reset (ReplaceCurrentProjects), not a Clear and an Add per
        // row - each of those ran the window's whole grid sync and the chips rebuild.
        _currentProjects = new Kor.Operations.PMTools.BulkObservableCollection<WorkloadMeetingProject>();
        CurrentProjects = _currentProjects;
        NewMeetingCommand = new AsyncRelayCommand(_ => NewMeetingAsync());
        SaveMeetingCommand = new AsyncRelayCommand(_ => SaveMeetingAsync());
        ToggleMeetingModeCommand = new AsyncRelayCommand(_ => { IsMeetingMode = !IsMeetingMode; return Task.CompletedTask; });
        PriorityProjects = new ObservableCollection<WorkloadMeetingProjectRow>();
        PriorityProjects.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasPriorityProjects));
            OnPropertyChanged(nameof(CanExportMeeting));
            OnPropertyChanged(nameof(ShowNoPrioritiesYet));
        };
        // Round 52: chips summarize the selected meeting's priorities (P1 ×3 …).
        // CurrentProjects is only ever mutated on the dispatcher, so one hook
        // covers every rebuild path (load, selection change, upsert refresh).
        CurrentProjects.CollectionChanged += (_, _) => RebuildPriorityChips();
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Round 52f (review finding 4): raised on the UI thread whenever
    /// a project's meeting notes change through ANY surface (board, grid
    /// editor, orphan panel) so the window can mirror the text onto the
    /// matching grid row — without it, board edits never reached
    /// PmProjectRow.MeetingNotes and a later grid edit overwrote the newer
    /// board text. Args: (wbs1, notes).</summary>
    public event Action<string, string>? ProjectNotesUpdated;

    public ObservableCollection<WorkloadMeeting> Meetings { get; }

    public WorkloadMeeting? SelectedMeeting
    {
        get => _selectedMeeting;
        set
        {
            if (ReferenceEquals(_selectedMeeting, value))
            {
                return;
            }

            var previousMeeting = _selectedMeeting;
            _selectedMeeting = value;
            _meetingReading = value is not null;
            OnPropertyChanged();
            // Round 1, 26 and 23: the other meeting's priorities and notes go at once; its own text came with the list. They
            // used to stay under the new date until its rows were read, and for good when that read failed. Notes still on
            // their way to the database are held apart (_pendingProjectNotes, _pendingNotesValue) and are flushed below.
            ShowMeetingWithoutRows(value);
            OnPropertyChanged(nameof(IsCurrentMeeting));
            OnPropertyChanged(nameof(IsViewingPastMeeting));
            OnPropertyChanged(nameof(MeetingHeading));
            OnPropertyChanged(nameof(ShowNoPrioritiesYet));
            var gen =System.Threading.Interlocked.Increment(ref _meetingSelectionGeneration);
            _ = HandleSelectedMeetingChangedAsync(previousMeeting, value, gen);
        }
    }

    /// <summary>The latest meeting, with its rows read: the only one that can be edited. While its rows are being read,
    /// or could not be, it is not editable, or a note typed on a job would replace the one in the database that was never shown.</summary>
    public bool IsCurrentMeeting => !_meetingUnread && !_meetingReading && IsLatestSelected;

    private bool IsLatestSelected => SelectedMeeting != null && Meetings.Count > 0 && SelectedMeeting.Id == Meetings[0].Id;

    public bool IsViewingPastMeeting => SelectedMeeting != null && Meetings.Count > 0 && !IsLatestSelected;

    // Round 1, 26: true after a read of the selected meeting (or of the meeting list) failed, until one succeeds.
    private bool _meetingUnread;
    // True from the moment a meeting is picked (or the window opens) until its rows are in or the read failed.
    private bool _meetingReading;

    /// <summary>The end of a read: its rows are in (false) or it failed (true).</summary>
    private void SetMeetingUnread(bool unread)
    {
        _meetingUnread = unread;
        _meetingReading = false;
        OnPropertyChanged(nameof(IsCurrentMeeting));
        OnPropertyChanged(nameof(IsViewingPastMeeting));
        OnPropertyChanged(nameof(ShowNoPrioritiesYet));
        OnPropertyChanged(nameof(MeetingHeading));
    }

    public string MeetingHeading => _selectedMeeting is { } m ? $"Workload Meeting — {m.MeetingDate:MMMM d, yyyy}"
        : _meetingUnread ? "Workload Meeting — (the meetings could not be read)"
        : "Workload Meeting — (no meeting yet)";

    /// <summary>"No priorities set yet" is said of a meeting that was read, never of one that was not.</summary>
    public bool ShowNoPrioritiesYet => !HasPriorityProjects && !_meetingUnread && !_meetingReading;

    private void ShowMeetingWithoutRows(WorkloadMeeting? meeting)
    {
        _suppressMeetingNotesSave = true;
        try
        {
            ReplaceCurrentProjects(Array.Empty<WorkloadMeetingProject>());
            RefreshPriorityProjects();
            MeetingNotes = meeting?.Notes ?? string.Empty;
        }
        finally { _suppressMeetingNotesSave = false; }
    }

    public string MeetingNotes
    {
        get => _meetingNotes;
        set
        {
            var normalized = value ?? string.Empty;
            if (string.Equals(_meetingNotes, normalized, StringComparison.Ordinal))
            {
                return;
            }

            _meetingNotes = normalized;
            if (SelectedMeeting != null)
            {
                SelectedMeeting.Notes = normalized;
            }

            OnPropertyChanged();
            OnPropertyChanged(nameof(CanExportMeeting));

            // Round 52k (review): VM-layer read-only guard, matching the
            // per-project notes paths. Past meetings are read-only; the UI
            // disables this TextBox, but don't rely on IsEnabled alone — never
            // schedule a save for a meeting that isn't the current one.
            if (_suppressMeetingNotesSave || SelectedMeeting == null || !IsCurrentMeeting)
            {
                return;
            }

            ScheduleMeetingNotesSave(SelectedMeeting.Id, normalized);
        }
    }

    public ObservableCollection<WorkloadMeetingProject> CurrentProjects { get; }

    private readonly Kor.Operations.PMTools.BulkObservableCollection<WorkloadMeetingProject> _currentProjects;

    /// <summary>D10: the meeting's rows replaced in one notification.</summary>
    private void ReplaceCurrentProjects(System.Collections.Generic.IEnumerable<WorkloadMeetingProject> projects)
        => _currentProjects.ReplaceAll(projects);

    // ── C03 / C04 (row 2451): project notes not yet in the database ──
    // A note's save waits 600 ms (ScheduleProjectNotesSave). Until it lands, the latest text exists
    // only here, so anything that copies or re-reads the meeting must see it: New Meeting flushes it
    // into the old meeting BEFORE creating the new one (C03 - after, the latest-meeting guard refuses
    // it and carry-forward never copies it), and a priority save's re-read keeps a row that is only
    // in memory so far (C04 - the first note on a job with no meeting row).
    private readonly ConcurrentDictionary<string, (Guid MeetingId, string Notes, int Version)> _pendingProjectNotes = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<Task, byte> _projectNoteSavesInFlight = new();
    private readonly ConcurrentDictionary<string, Guid> _rowsNotYetRead = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>C04: the rows a priority save re-read, with this client's newer in-memory state kept:
    /// each re-read row takes the in-memory note (Round 52f - the in-memory copy is never older than the
    /// database for this client), and a row that is only in memory so far (<paramref name="notYetRead"/>:
    /// added here, its first note still on the debounce) is kept when it has a note, instead of
    /// disappearing until the next meeting load.</summary>
    internal static System.Collections.Generic.List<WorkloadMeetingProject> MergeReadback(
        System.Collections.Generic.IReadOnlyList<WorkloadMeetingProject> readback,
        System.Collections.Generic.IReadOnlyList<WorkloadMeetingProject> inMemory,
        System.Collections.Generic.ICollection<string> notYetRead)
    {
        var memory = new System.Collections.Generic.Dictionary<string, WorkloadMeetingProject>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in inMemory) memory.TryAdd(m.Wbs1, m);

        var merged = new System.Collections.Generic.List<WorkloadMeetingProject>();
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in readback)
        {
            if (memory.TryGetValue(p.Wbs1, out var live)) p.Notes = live.Notes;
            merged.Add(p);
            seen.Add(p.Wbs1);
        }
        foreach (var m in inMemory)
        {
            if (!seen.Contains(m.Wbs1) && notYetRead.Contains(m.Wbs1) && !string.IsNullOrWhiteSpace(m.Notes))
                merged.Add(m);
        }
        return merged;
    }

    /// <summary>C03: save every project note still waiting on its debounce for <paramref name="meetingId"/>
    /// now, and wait for saves already on their way, so the database holds the latest text before the
    /// caller copies or leaves the meeting. Returns false when the store refused a write (stale meeting).</summary>
    internal async Task<bool> FlushPendingProjectNotesAsync(Guid? meetingId, CancellationToken ct = default)
    {
        if (meetingId is null) return true;
        var toSave = new System.Collections.Generic.List<(string Wbs1, (Guid MeetingId, string Notes, int Version) Pending)>();
        // Review 3842: the version bump shares a gate with the timer's check-and-claim
        // (TryClaimProjectNoteSave), so a timer either sees the bump and stops, or has already put its save
        // in _projectNoteSavesInFlight, where the WhenAll below waits for it.
        lock (_projectNoteSaveGate)
        {
            foreach (var (wbs1, pending) in _pendingProjectNotes.ToArray())
            {
                if (pending.MeetingId != meetingId.Value) continue;
                // Invalidate the queued timer so it does not write the same text again afterwards.
                _projectNotesVersions.AddOrUpdate(wbs1, 1, (_, v) => v + 1);
                toSave.Add((wbs1, pending));
            }
        }
        // Review 4085: a save of OLDER text that claimed before the bump may still be on its way. Let it
        // land first, so the newest text sent below is the last write and cannot be overwritten by it.
        // If that older save fails, the newest text is still sent; the failure is rethrown afterwards,
        // which is when the caller saw it before this wait was added (review 4100).
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? olderSaveFailed = null;
        try
        {
            await Task.WhenAll(_projectNoteSavesInFlight.Keys.ToArray()).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            olderSaveFailed = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
        }
        var ok = true;
        foreach (var (wbs1, pending) in toSave)
            ok &= await SaveProjectNoteNowAsync(pending.MeetingId, wbs1, pending.Notes, pending.Version, ct).ConfigureAwait(false);
        await Task.WhenAll(_projectNoteSavesInFlight.Keys.ToArray()).ConfigureAwait(false);
        olderSaveFailed?.Throw();
        return ok;
    }

    private readonly object _projectNoteSaveGate = new();

    /// <summary>Review 3842: the debounce timer's last version check and its registration as in flight, in
    /// one step under the flush's gate. Returns null when the version moved on (edited again, or flushed).
    /// The caller completes the returned claim when its save has finished.</summary>
    private TaskCompletionSource? TryClaimProjectNoteSave(string wbs1, int version)
    {
        lock (_projectNoteSaveGate)
        {
            if (!_projectNotesVersions.TryGetValue(wbs1, out var currentVersion) || currentVersion != version) return null;
            var claim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _projectNoteSavesInFlight.TryAdd(claim.Task, 0);
            return claim;
        }
    }

    /// <summary>The one project-note write; tracked while in flight so a flush can wait for it, and the
    /// pending entry for this version cleared once it has been sent.</summary>
    private async Task<bool> SaveProjectNoteNowAsync(Guid meetingId, string wbs1, string notes, int version, CancellationToken ct)
    {
        var save = _store.SaveProjectNotesAsync(meetingId, wbs1, notes, ct);
        _projectNoteSavesInFlight.TryAdd(save, 0);
        try
        {
            return await save.ConfigureAwait(false);
        }
        finally
        {
            _projectNoteSavesInFlight.TryRemove(save, out _);
            if (_pendingProjectNotes.TryGetValue(wbs1, out var p) && p.Version == version)
                _pendingProjectNotes.TryRemove(new System.Collections.Generic.KeyValuePair<string, (Guid, string, int)>(wbs1, p));
        }
    }

    public ObservableCollection<WorkloadMeetingProjectRow> PriorityProjects { get; }

    /// <summary>Any P1-P5 job in the meeting (row 2440: PriorityProjects also holds P0 jobs kept for their note).</summary>
    public bool HasPriorityProjects => PriorityProjects.Any(p => Kor.Operations.PMTools.PmToolsViewModel.IsPrioritised(p.Priority));

    /// <summary>Third review, 3-33: a meeting is worth a workbook when it has a priority or a note (its own, or a job's): the export keeps
    /// such notes, and the button was off without a priority.</summary>
    public bool CanExportMeeting => HasPriorityProjects || !string.IsNullOrWhiteSpace(MeetingNotes) || PriorityProjects.Any(p => !string.IsNullOrWhiteSpace(p.Notes));

    /// <summary>Round 52: per-priority counts for the toolbar chips (P1 ×3 …),
    /// rebuilt whenever CurrentProjects changes. Clicking a chip jumps the
    /// window's PM grids to the first row at that priority.</summary>
    public ObservableCollection<WorkloadMeetingPriorityChip> PriorityChips { get; } = new();

    private void RebuildPriorityChips()
    {
        PriorityChips.Clear();
        foreach (var chip in CurrentProjects
                     .Where(p => Kor.Operations.PMTools.PmToolsViewModel.IsPrioritised(p.Priority))
                     .GroupBy(p => p.Priority)
                     .OrderBy(g => g.Key)
                     .Select(g => new WorkloadMeetingPriorityChip { Priority = g.Key, Count = g.Count() }))
        {
            PriorityChips.Add(chip);
        }
    }

    public void SetPriorityProjectRows(System.Collections.Generic.IEnumerable<WorkloadMeetingProjectRow> rows)
    {
        foreach (var existing in PriorityProjects)
            existing.NotesChanged -= OnProjectNotesChanged;

        // Callers pass lazy Selects that build new rows on every enumeration: materialise once
        // so the deadline lands on the same instances that are added.
        var list = rows.ToList();
        PriorityProjects.Clear();

        foreach (var row in list)
        {
            row.NextDeadline = NextDeadlineFor(row.Wbs1);
            row.PastNotCompletedCount = PastNotCompletedFor(row.Wbs1);
        }

        foreach (var row in ApplySortOrder(list))
        {
            row.NotesChanged += OnProjectNotesChanged;
            PriorityProjects.Add(row);
        }
        RebuildDueLists();
    }

    // ── Spec R1-R5 (docs/KOR-PMTools-Redesign-Spec-2026-11-26.md): the top list ──
    // Every prioritised (P1-P5) project of the meeting, split by its next Deltek deadline:
    // due inside the look-ahead window (date order), or with no future deadline at all.
    // Projects whose next deadline is beyond the window are counted, not listed.
    // DueProjects and NoDeadlineProjects hold the SAME row instances as PriorityProjects,
    // so notes typed in either list save through the existing NotesChanged path.

    private Kor.Operations.Financials.ProjectDeadlines _deadlines = Kor.Operations.Financials.ProjectDeadlines.None;
    private int _lookAheadWeeks = 2;
    private int _laterThanWindowCount;
    private string? _deadlinesError;
    private bool _deadlinesRead;   // false until a Deltek read of the deadlines has landed, and after one that failed
    private string? _jobNamesError;

    /// <summary>The window choices offered (spec D3).</summary>
    public int[] LookAheadChoices { get; } = { 2, 3, 4, 6 };

    /// <summary>Look-ahead window in weeks; default two (spec D3).</summary>
    public int LookAheadWeeks
    {
        get => _lookAheadWeeks;
        set
        {
            if (value <= 0 || _lookAheadWeeks == value) return;
            _lookAheadWeeks = value;
            OnPropertyChanged();
            RebuildDueLists();
        }
    }

    public ObservableCollection<WorkloadMeetingProjectRow> DueProjects { get; } = new();

    public ObservableCollection<WorkloadMeetingProjectRow> NoDeadlineProjects { get; } = new();

    private bool HasDueProjects => DueProjects.Count > 0;   // read only by ShowNothingDue since round 1; no binding

    public bool HasNoDeadlineProjects => NoDeadlineProjects.Count > 0;

    /// <summary>Round 1, 20: without a read of the deadlines, nobody can say that a job has none in Deltek.</summary>
    public string NoDeadlineTitle => _deadlinesRead ? $"No deadline in Deltek ({NoDeadlineProjects.Count})"
        : $"Prioritised, deadlines not read ({NoDeadlineProjects.Count})";

    public string NoDeadlineNote => _deadlinesRead
        ? "Prioritised, but no deadline dated today or later in Deltek. Enter the next deadline in the project's Deadlines grid in Deltek to place the job above."
        : HasDeadlinesError ? "The deadlines could not be read from Deltek, so these jobs may well have one. Press Refresh to try again."
        : "The deadlines are still being read from Deltek.";

    /// <summary>"Nothing due in this window" is said only when the deadlines were read.</summary>
    public bool ShowNothingDue => _deadlinesRead && !HasDueProjects;

    /// <summary>Round 1, 22: set while names and PMs of jobs outside the grid could not be read.</summary>
    public string? JobNamesError
    {
        get => _jobNamesError;
        set
        {
            if (_jobNamesError == value) return;
            _jobNamesError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasJobNamesError));
        }
    }

    /// <summary>True while names and PMs of jobs outside the grid are on their way: no report without them.</summary>
    internal bool JobNamesReading { get; set; }

    public bool HasJobNamesError => !string.IsNullOrEmpty(_jobNamesError);

    /// <summary>Why the report email cannot be drafted now, or null when everything it says was read (round 1, 20).</summary>
    public string? ReportRefusal =>
        _meetingUnread ? "The report was not drafted: this meeting's priorities could not be read."
        : _meetingReading ? "The report was not drafted: this meeting's priorities are still being read. Try again in a moment."
        : HasDeadlinesError ? "The report was not drafted: the deadlines could not be read from Deltek, and the report would tell the PMs that their jobs have none. Press Refresh, then try again."
        : !_deadlinesRead ? "The report was not drafted: the deadlines are still being read from Deltek. Try again in a moment."
        : JobNamesReading ? "The report was not drafted: the names and PMs of some jobs are still being read from Deltek. Try again in a moment."
        : HasJobNamesError ? "The report was not drafted. " + _jobNamesError
        : null;

    public string LaterThanWindowText => _laterThanWindowCount == 0
        ? ""
        : $"{_laterThanWindowCount} prioritised project{(_laterThanWindowCount == 1 ? "" : "s")} due later than {LookAheadWeeks} weeks";

    /// <summary>Set when the Deltek deadline read failed; the list then shows every prioritised
    /// project as having no deadline, so the message says why.</summary>
    public string? DeadlinesError
    {
        get => _deadlinesError;
        private set { _deadlinesError = value; OnPropertyChanged(); OnPropertyChanged(nameof(HasDeadlinesError)); }
    }

    public bool HasDeadlinesError => !string.IsNullOrEmpty(_deadlinesError);

    /// <summary>The project's next deadline from the map read once per window (SetDeadlines), for
    /// the top list and the grid rows alike; null when none.</summary>
    public Kor.Operations.Financials.ProjectDeadline? NextDeadlineFor(string wbs1) => _deadlines.NextFor(wbs1);

    /// <summary>Row 2442: the project's deliverables dated in the past and never marked completed in Deltek.</summary>
    public int PastNotCompletedFor(string wbs1) => _deadlines.PastNotCompletedFor(wbs1);

    /// <summary>Install the deadline lookup read from Deltek. The window then re-syncs
    /// (SyncMeetingPrioritiesToRows), which re-splits the top list through SetPriorityProjectRows
    /// and sets the grid rows. Call on the UI thread.</summary>
    public void SetDeadlines(Kor.Operations.Financials.ProjectDeadlines? deadlines, string? error = null)
    {
        _deadlines = deadlines ?? Kor.Operations.Financials.ProjectDeadlines.None;
        _deadlinesRead = deadlines is not null;
        DeadlinesError = error;
        OnPropertyChanged(nameof(NoDeadlineTitle));
        OnPropertyChanged(nameof(NoDeadlineNote));
        OnPropertyChanged(nameof(ShowNothingDue));
    }

    private void RebuildDueLists()
    {
        var split = SplitByDeadline(PriorityProjects, DateTime.Today, LookAheadWeeks);
        DueProjects.Clear();
        foreach (var r in split.Due) DueProjects.Add(r);
        NoDeadlineProjects.Clear();
        foreach (var r in split.NoDeadline) NoDeadlineProjects.Add(r);
        _laterThanWindowCount = split.LaterCount;
        OnPropertyChanged(nameof(HasNoDeadlineProjects));
        OnPropertyChanged(nameof(NoDeadlineTitle));
        OnPropertyChanged(nameof(ShowNothingDue));
        OnPropertyChanged(nameof(LaterThanWindowText));
    }

    /// <summary>The split behind the top list, kept pure for tests. Only P1-P5 rows count.
    /// Due: next deadline on or before today + weeks*7 days, ordered by date, then priority,
    /// then name. No deadline: no future deadline, ordered by priority then name.</summary>
    internal static (System.Collections.Generic.List<WorkloadMeetingProjectRow> Due,
                     System.Collections.Generic.List<WorkloadMeetingProjectRow> NoDeadline,
                     int LaterCount)
        SplitByDeadline(System.Collections.Generic.IEnumerable<WorkloadMeetingProjectRow> rows, DateTime today, int weeks)
        => SplitByDeadline(rows, r => r.Priority, r => r.NextDeadline?.Date, r => r.ProjectName, today, weeks);

    /// <summary>D09 (row 2451): the ONE dated partition, for the window's top list and the emailed report
    /// (WorkloadMeetingReport), which had their own copies and disagreed. Only P1-P5 count. Due: a next
    /// deadline on or before today + weeks*7 days, by date, priority, name - INCLUDING one dated before
    /// today, which only a deadline map read on an earlier day can hold (the window left open overnight):
    /// it is overdue and still not done, so it stays on the list rather than vanishing from both. No
    /// deadline: none, by priority then name. Later: counted, not listed.</summary>
    internal static (System.Collections.Generic.List<T> Due, System.Collections.Generic.List<T> NoDeadline, int LaterCount)
        SplitByDeadline<T>(System.Collections.Generic.IEnumerable<T> rows, Func<T, int> priority, Func<T, DateTime?> due,
                           Func<T, string> name, DateTime today, int weeks)
    {
        var end = today.Date.AddDays(weeks * 7);
        var prioritised = rows.Where(r => Kor.Operations.PMTools.PmToolsViewModel.IsPrioritised(priority(r))).ToList();
        var dueList = prioritised
            .Where(r => due(r) is { } d && d.Date <= end)
            .OrderBy(r => due(r)!.Value)
            .ThenBy(priority)
            .ThenBy(name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var none = prioritised
            .Where(r => due(r) is null)
            .OrderBy(priority)
            .ThenBy(name, StringComparer.OrdinalIgnoreCase)
            .ToList();
        var later = prioritised.Count(r => due(r) is { } d && d.Date > end);
        return (dueList, none, later);
    }

    /// <summary>
    /// Round 39b (T2.001): project <see cref="CurrentProjects"/> into the
    /// <see cref="PriorityProjects"/> grid. Owned by the VM so the meeting
    /// window shows priorities even when it is opened in isolation (without
    /// PmCapacityWindow). The optional <paramref name="enrich"/> lookup lets
    /// the capacity window inject ProjectName / PmName from its own
    /// PmToolsViewModel rows.
    ///
    /// Round 40 (R4-T2.001): when no enricher is supplied, preserve any
    /// existing enriched ProjectName / PmName already on PriorityProjects
    /// instead of falling back to the Wbs1 number. This matters after a
    /// successful priority save: <see cref="UpsertPriorityFromUiAsync"/>
    /// rebuilds CurrentProjects, the capacity window's CollectionChanged
    /// handler fires during the rebuild and enriches via its lookup, and
    /// THEN the VM calls this method with no enricher. Without the preserve
    /// step that final call clobbered the enriched names back to Wbs1.
    /// </summary>
    public void RefreshPriorityProjects(Func<string, (string? Name, string? Pm, string? DraftingManager)>? enrich = null)
    {
        // Snapshot existing enrichment (Wbs1 -> ProjectName/PmName/DraftingManagerName) when we're
        // running without an enricher, so we keep what the capacity window
        // already wrote.
        var preserved = enrich is null
            ? PriorityProjects.ToDictionary(p => p.Wbs1, p => (p.ProjectName, p.PmName, p.DraftingManagerName), StringComparer.OrdinalIgnoreCase)
            : null;

        var projected = CurrentProjects.Select(p =>
        {
            string? name = null;
            string? pm = null;
            string? draftingManager = null;   // row 8516: carried exactly as the PM name is
            if (enrich is not null)
            {
                var hit = enrich(p.Wbs1);
                name = hit.Name;
                pm = hit.Pm;
                draftingManager = hit.DraftingManager;
            }
            else if (preserved is not null && preserved.TryGetValue(p.Wbs1, out var prior))
            {
                // Treat "ProjectName == Wbs1" as un-enriched so we don't lock
                // in the fallback name forever.
                if (!string.IsNullOrWhiteSpace(prior.ProjectName)
                    && !string.Equals(prior.ProjectName, p.Wbs1, StringComparison.OrdinalIgnoreCase))
                {
                    name = prior.ProjectName;
                }
                if (!string.IsNullOrWhiteSpace(prior.PmName))
                {
                    pm = prior.PmName;
                }
                if (!string.IsNullOrWhiteSpace(prior.DraftingManagerName))
                {
                    draftingManager = prior.DraftingManagerName;
                }
            }

            return new WorkloadMeetingProjectRow
            {
                MeetingId = p.MeetingId,
                Wbs1 = p.Wbs1,
                Priority = p.Priority,
                Notes = p.Notes ?? string.Empty,
                ProjectName = !string.IsNullOrWhiteSpace(name) ? name! : p.Wbs1,
                PmName = pm ?? string.Empty,
                DraftingManagerName = draftingManager ?? string.Empty,
            };
        });
        SetPriorityProjectRows(projected);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (_isBusy == value)
            {
                return;
            }

            _isBusy = value;
            OnPropertyChanged();
        }
    }

    /// <summary>Short status label shown in the UI. Empty when idle.</summary>
    public string ActivityText
    {
        get => _activityText;
        private set
        {
            var v = value ?? string.Empty;
            if (_activityText == v) return;
            _activityText = v;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsActive));
        }
    }

    public bool IsActive => !string.IsNullOrEmpty(_activityText);

    /// <summary>Non-null when the last operation failed. Null when healthy.</summary>
    public string? MeetingError
    {
        get => _meetingError;
        private set
        {
            if (_meetingError == value) return;
            _meetingError = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HasMeetingError));
        }
    }

    public bool HasMeetingError => _meetingError != null;

    /// <summary>Row 2440: true once the database allows a note on a job with no priority (migration 013).
    /// The window asks before a priority clear only while this is false (the clear deletes the note).</summary>
    public bool AllowsNotesWithoutPriority => _store.AllowsNotesWithoutPriority;

    internal const string NotesNeedPriorityMessage =
        "This job has no priority, and a note on a job with no priority needs a database update (KorTransmittals migration 013) "
        + "that has not been applied yet. Give the job a priority to keep a note on it. "
        // M03 (row 2451): the window checks for 013 when it opens (EnsureTablesAsync); Refresh does not.
        + "Once the update is applied, close and reopen this window.";

    public ICommand NewMeetingCommand { get; }

    public ICommand SaveMeetingCommand { get; }

    /// <summary>
    /// Round 52: Meeting Mode reshapes the PM Groups grid for running the
    /// meeting in the room \u2014 deep-dive financial columns hide (the sections
    /// keep whichever are open, row 2437). The window owns the visual reactions; this is just the
    /// switch (lives here so the grid's column bindings, the toolbar button,
    /// and the window code-behind all observe one source of truth).
    /// </summary>
    public bool IsMeetingMode
    {
        get => _isMeetingMode;
        private set
        {
            if (_isMeetingMode == value) return;
            _isMeetingMode = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(MeetingModeToggleLabel));
            OnPropertyChanged(nameof(HideDraftDetail));
        }
    }

    // Spec R15 (Jim 13 Mar 30:04): in the drafters' pass the room needs "the drafting budget
    // hours, and are we on track" - so the draft-hours columns stay visible in Meeting Mode
    // while the lists are grouped by drafting manager. Set by the window from the Group switch.
    private bool _showDraftingDetail;

    public bool ShowDraftingDetail
    {
        get => _showDraftingDetail;
        set
        {
            if (_showDraftingDetail == value) return;
            _showDraftingDetail = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(HideDraftDetail));
        }
    }

    public bool HideDraftDetail => _isMeetingMode && !_showDraftingDetail;

    // In Meeting Mode (the simple default) the button offers the escape to
    // financials; out of it, the button offers the way back to the simple view.
    public string MeetingModeToggleLabel => _isMeetingMode ? "Show $ Detail" : "\u2190 Meeting View";

    public ICommand ToggleMeetingModeCommand { get; }

    /// <summary>
    /// Round 39b (T2.002): now returns whether the priority was persisted.
    /// The capacity window uses this to revert <c>MeetingPriority</c> on the
    /// affected row when the store rejects the change \u2014 without it the row
    /// kept showing the new priority while the database had the old one.
    /// </summary>
    public async Task<bool> UpsertPriorityFromUiAsync(string wbs1, int priority)
    {
        var selection = SelectedMeeting;
        // Round 52k (review): VM-layer read-only guard. The caller
        // (PriorityComboBox_SelectionChanged) already checks IsCurrentMeeting,
        // but priority writes were the one path gated only in the UI while
        // notes were gated in the VM — close the asymmetry so no future caller
        // can persist a priority into a past meeting.
        if (selection == null || !IsCurrentMeeting || string.IsNullOrWhiteSpace(wbs1)) return false;

        // Row 2440: with the 0-5 CHECK (migration 013) clearing keeps the job at Priority 0 when
        // it has a note; the store is handed the in-memory note (canonical: every edit path writes
        // CurrentProjects.Notes synchronously) so a note still in the debounce queue counts, and the
        // queued save then lands on the kept row.
        // Round 52j (review finding 3), still true on the old 1-5 CHECK: unsetting priority (0)
        // DELETEs the row and the note on it. A note typed in the last 600ms would UPDATE zero
        // rows — a silent no-op that misleads the user into thinking it saved — so invalidate that
        // pending save (bump the version so the queued closure drops itself).
        string? keepNotes = null;
        if (priority == 0)
        {
            if (_store.AllowsNotesWithoutPriority)
                keepNotes = CurrentProjects.FirstOrDefault(p => string.Equals(p.Wbs1, wbs1, StringComparison.OrdinalIgnoreCase))?.Notes;
            else
            {
                _projectNotesVersions.AddOrUpdate(wbs1, 1, (_, v) => v + 1);
                _pendingProjectNotes.TryRemove(wbs1, out _);   // the clear deletes the row; nothing to flush
            }
        }
        // C04: this upsert writes (or deletes) the job's row itself, so the re-read is the truth for it.
        _rowsNotYetRead.TryRemove(wbs1, out _);

        // Snapshot the current meeting selection generation so we can detect if the user switched meetings
        // while our async work was in flight.
        var genAtStart = System.Threading.Interlocked.Read(ref _meetingSelectionGeneration);
        var ok = false;
        var stale = false;
        await RunBusyAsync(async () =>
        {
            ActivityText = "Saving\u2026";
            MeetingError = null;
            try
            {
                if (!await _store.UpsertProjectPriorityAsync(selection.Id, wbs1, priority, notes: keepNotes).ConfigureAwait(false))
                {
                    // Refused: somebody created a newer meeting after this window loaded its
                    // list. Handled outside the busy block so the reload isn't nested here.
                    stale = true;
                    return;
                }

                var projects = await _store.GetProjectsForMeetingAsync(selection.Id).ConfigureAwait(false);
                // Drop stale refresh if the user switched meetings after our save began.
                if (System.Threading.Interlocked.Read(ref _meetingSelectionGeneration) != genAtStart)
                {
                    ok = true; // the save itself succeeded; only the local refresh was dropped
                    return;
                }
                await _dispatcher.InvokeAsync(() =>
                {
                    // Round 52f (review finding 1): a notes edit younger than
                    // the 600ms debounce exists only in memory — this DB
                    // re-read would clobber it in the UI, and the close-flush
                    // would then persist the stale text over the debounced
                    // save (permanent loss). Every edit path updates
                    // CurrentProjects.Notes synchronously, so in-memory is
                    // never older than the DB for this client; overlay it.
                    // C04 (row 2451): and keep a row that is only in memory so far (a first note on
                    // another job, still on its debounce) - the re-read does not have it yet.
                    var notYetRead = _rowsNotYetRead.Where(kv => kv.Value == selection.Id).Select(kv => kv.Key)
                        .ToHashSet(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in projects) _rowsNotYetRead.TryRemove(p.Wbs1, out _);
                    ReplaceCurrentProjects(MergeReadback(projects, CurrentProjects.ToList(), notYetRead));
                    // Round 39b (T2.001): own the projection so the meeting
                    // window shows priorities without help from the capacity
                    // window. Basic enrichment only; the capacity window will
                    // overwrite with ProjectName/PmName when it's open.
                    RefreshPriorityProjects();
                });
                ok = true;
            }
            catch (Exception ex)
            {
                MeetingError = "Failed to save priority.";
                _logger.LogError(ex, "Failed to upsert priority for {Wbs1} in meeting {MeetingId}.", wbs1, selection.Id);
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
        if (stale)
        {
            await HandleStaleMeetingRejectionAsync($"priority change on {wbs1}").ConfigureAwait(false);
        }

        return ok;
    }

    /// <summary>
    /// The store refused a write because a newer meeting exists. This window cannot discover
    /// that on its own: <see cref="LoadAsync"/> runs once from Window_Loaded, the Refresh
    /// button reloads Deltek project data rather than the meeting list, and there is no timer.
    /// So reload the list and say plainly what happened. The refused edit is deliberately not
    /// replayed into the new meeting — moving somebody's change onto a meeting they were not
    /// looking at, possibly over someone else's value, is their call to make, not ours.
    /// </summary>
    private async Task HandleStaleMeetingRejectionAsync(string what)
    {
        _logger.LogWarning(
            "Refused {What}: the selected meeting is no longer the latest. Reloading meetings.", what);

        await LoadAsync().ConfigureAwait(false);

        // LoadAsync clears MeetingError, so the message goes on after it, not before.
        await _dispatcher.InvokeAsync(() =>
        {
            MeetingError = "A newer meeting was created after this window was opened, so the change "
                         + "was not saved. The meeting list has been reloaded — please re-enter it.";
        });
    }

    public async Task LoadAsync()
    {
        await RunBusyAsync(async () =>
        {
            ActivityText = "Loading\u2026";
            MeetingError = null;
            try
            {
                // Fresh user-initiated action — invalidate any in-flight stale async loads.
                var gen = System.Threading.Interlocked.Increment(ref _meetingSelectionGeneration);
                await _dispatcher.InvokeAsync(() =>
                {
                    if (_selectedMeeting is not null) return;   // a reload keeps the rows on screen until the new ones are in
                    _meetingReading = true;
                    OnPropertyChanged(nameof(ShowNoPrioritiesYet));
                });

                await _store.EnsureTablesAsync().ConfigureAwait(false);
                // The grid's notes gate binds this; it is known only once EnsureTablesAsync has looked.
                await _dispatcher.InvokeAsync(() => OnPropertyChanged(nameof(AllowsNotesWithoutPriority)));
                var meetings = await _store.GetAllMeetingsAsync().ConfigureAwait(false);

                await _dispatcher.InvokeAsync(() =>
                {
                    Meetings.Clear();
                    foreach (var meeting in meetings)
                    {
                        Meetings.Add(meeting);
                    }
                });

                if (meetings.Count == 0)
                {
                    await _dispatcher.InvokeAsync(() => SetMeetingUnread(false));   // read, and there is none yet
                    await ApplyMeetingSelectionAsync(null, Array.Empty<WorkloadMeetingProject>(), gen).ConfigureAwait(false);
                    return;
                }

                var selected = meetings[0];
                var projects = await _store.GetProjectsForMeetingAsync(selected.Id).ConfigureAwait(false);
                await ApplyMeetingSelectionAsync(selected, projects, gen).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load workload meetings.");
                await _dispatcher.InvokeAsync(() =>
                {
                    // Rows of a meeting still in the list are its own, read earlier; anything else on screen was not read.
                    var kept = _selectedMeeting is not null && Meetings.Contains(_selectedMeeting) && !_meetingUnread && !_meetingReading;
                    if (!kept)
                    {
                        _selectedMeeting = null;
                        OnPropertyChanged(nameof(SelectedMeeting));
                        ShowMeetingWithoutRows(null);
                        SetMeetingUnread(true);
                    }
                    MeetingError = kept
                        ? "The meetings could not be read again. The priorities shown were read earlier and may be out of date. Check your connection, then close and reopen this window."
                        : "The meetings could not be read, so no priorities are shown. Check your connection, then close and reopen this window.";
                });
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
    }

    private async Task HandleSelectedMeetingChangedAsync(WorkloadMeeting? previousMeeting, WorkloadMeeting? currentMeeting, long gen)
    {
        try
        {
            if (previousMeeting != null)
            {
                await FlushPendingNotesSaveAsync(previousMeeting.Id).ConfigureAwait(false);
                await FlushPendingProjectNotesAsync(previousMeeting.Id).ConfigureAwait(false);
            }

            if (currentMeeting == null)
            {
                await ApplyMeetingSelectionAsync(null, Array.Empty<WorkloadMeetingProject>(), gen).ConfigureAwait(false);
                return;
            }

            await RunBusyAsync(async () =>
            {
                ActivityText = "Loading\u2026";
                MeetingError = null;
                try
                {
                    var projects = await _store.GetProjectsForMeetingAsync(currentMeeting.Id).ConfigureAwait(false);
                    // Apply will fence internally against stale generation — pass ours in.
                    await ApplyMeetingSelectionAsync(currentMeeting, projects, gen).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to load workload meeting projects for meeting {MeetingId}.", currentMeeting.Id);
                    await _dispatcher.InvokeAsync(() =>
                    {
                        if (System.Threading.Interlocked.Read(ref _meetingSelectionGeneration) != gen) return;   // another is shown now
                        ShowMeetingWithoutRows(currentMeeting);
                        SetMeetingUnread(true);
                        MeetingError = $"The priorities and project notes of the {currentMeeting.MeetingDate:MMMM d, yyyy} meeting could not be read, so none are shown. Pick another meeting and come back to try again.";
                    });
                }
            }).ConfigureAwait(false);
            ActivityText = string.Empty;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to handle workload meeting selection change.");
        }
    }

    internal async Task NewMeetingAsync()
    {
        await RunBusyAsync(async () =>
        {
            ActivityText = "Creating meeting\u2026";
            MeetingError = null;
            try
            {
                await FlushPendingNotesSaveAsync(SelectedMeeting?.Id).ConfigureAwait(false);
                // C03 (row 2451): the project notes too, while the old meeting is still the latest, so the
                // carry-forward below copies their newest text and none is refused after the create.
                await FlushPendingProjectNotesAsync(SelectedMeeting?.Id).ConfigureAwait(false);

                // Fresh user action — advance the generation so any in-flight async loads are dropped.
                var gen = System.Threading.Interlocked.Increment(ref _meetingSelectionGeneration);

                var previousMeeting = await _dispatcher.InvokeAsync(() => Meetings.Count > 0 ? Meetings[0] : null);
                var newMeeting = await _store.CreateMeetingAsync(DateTime.Today, _currentUserUpn).ConfigureAwait(false);

                if (previousMeeting != null)
                {
                    await _store.CarryForwardProjectsAsync(previousMeeting.Id, newMeeting.Id).ConfigureAwait(false);
                }

                var projects = await _store.GetProjectsForMeetingAsync(newMeeting.Id).ConfigureAwait(false);

                await _dispatcher.InvokeAsync(() =>
                {
                    Meetings.Insert(0, newMeeting);
                });

                await ApplyMeetingSelectionAsync(newMeeting, projects, gen).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                MeetingError = "Failed to create a new meeting.";
                _logger.LogError(ex, "Failed to create a new workload meeting.");
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
    }


    private void ScheduleMeetingNotesSave(Guid meetingId, string notes)
    {
        var version = Interlocked.Increment(ref _notesSaveVersion);
        lock (_notesGate)
        {
            _pendingNotesMeetingId = meetingId;
            _pendingNotesValue = notes;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(NotesSaveDelay, _disposeCts.Token).ConfigureAwait(false);

                // Review 3842 (same shape as the project notes): the version check and the registration as
                // in flight happen in one step under _notesGate, where the flush bumps the version, so a
                // flush either stops this save or waits for it.
                string? pendingNotes;
                TaskCompletionSource claim;
                lock (_notesGate)
                {
                    if (version != _notesSaveVersion || _pendingNotesMeetingId != meetingId)
                    {
                        return;
                    }

                    pendingNotes = _pendingNotesValue;
                    claim = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                    _meetingNotesSavesInFlight.TryAdd(claim.Task, 0);
                }

                try
                {
                    await ExecuteMeetingNotesSaveAsync(meetingId, pendingNotes).ConfigureAwait(false);
                }
                finally
                {
                    _meetingNotesSavesInFlight.TryRemove(claim.Task, out _);
                    claim.TrySetResult();
                }
            }
            catch (OperationCanceledException)
            {
                // Window closed — expected, nothing to do.
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to debounce workload meeting notes save for meeting {MeetingId}.", meetingId);
            }
        });
    }

    private async Task FlushPendingNotesSaveAsync(Guid? meetingId)
    {
        if (meetingId == null)
        {
            return;
        }

        bool mine;
        string? pendingNotes;
        lock (_notesGate)
        {
            mine = _pendingNotesMeetingId == meetingId.Value;
            pendingNotes = _pendingNotesValue;
            if (mine)
            {
                Interlocked.Increment(ref _notesSaveVersion);   // under the gate: see ScheduleMeetingNotesSave
            }
        }

        // A debounced save that claimed before the bump is still on its way: wait for it to land. It goes
        // first (review 4085), so the newest text sent below is the last write, not the older one.
        await Task.WhenAll(_meetingNotesSavesInFlight.Keys.ToArray()).ConfigureAwait(false);

        if (mine)
        {
            await ExecuteMeetingNotesSaveAsync(meetingId.Value, pendingNotes).ConfigureAwait(false);
        }
    }

    private readonly ConcurrentDictionary<Task, byte> _meetingNotesSavesInFlight = new();

    private async Task ExecuteMeetingNotesSaveAsync(Guid meetingId, string? notes)
    {
        var stale = false;
        await RunBusyAsync(async () =>
        {
            ActivityText = "Saving\u2026";
            try
            {
                // Guard against saving to a deleted meeting (debounce timer can fire after deletion).
                // Meetings is a UI-thread ObservableCollection — read via dispatcher to be thread-safe.
                var meetingExists = await _dispatcher.InvokeAsync(() => Meetings.Any(m => m.Id == meetingId));
                if (!meetingExists)
                {
                    _logger.LogWarning("Skipping notes save — meeting {MeetingId} no longer exists.", meetingId);
                    lock (_notesGate)
                    {
                        if (_pendingNotesMeetingId == meetingId)
                        {
                            _pendingNotesMeetingId = null;
                            _pendingNotesValue = null;
                        }
                    }
                    return;
                }

                var saved = await _store.SaveMeetingNotesAsync(meetingId, notes).ConfigureAwait(false);

                // Clear the pending slot either way: a refused save will be refused again, so
                // leaving it queued would only produce a second rejection on the next flush.
                lock (_notesGate)
                {
                    if (_pendingNotesMeetingId == meetingId)
                    {
                        _pendingNotesMeetingId = null;
                        _pendingNotesValue = null;
                    }
                }

                if (!saved)
                {
                    stale = true;
                }
            }
            catch (Exception ex)
            {
                MeetingError = "Failed to save notes.";
                _logger.LogError(ex, "Failed to save workload meeting notes for meeting {MeetingId}.", meetingId);
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
        if (stale)
        {
            await HandleStaleMeetingRejectionAsync("meeting notes").ConfigureAwait(false);
        }
    }

    private void OnProjectNotesChanged(WorkloadMeetingProjectRow row)
    {
        OnPropertyChanged(nameof(CanExportMeeting));
        if (_suppressProjectNotesRelay) return;
        if (!IsCurrentMeeting) return;

        ScheduleProjectNotesSave(row.MeetingId, row.Wbs1, row.Notes);
    }

    /// <summary>
    /// Round 52: write path for the PM Groups grid's row-details notes editor.
    /// Routes through the same per-Wbs1 debounce as the meeting board, and
    /// mirrors the text into the matching board row so both surfaces show the
    /// same note while the window is open. Row 2440: any job can carry a note.
    /// A job with no meeting row joins the meeting at Priority 0 (CurrentProjects
    /// gets the row now; the store's MERGE inserts it). While the database is
    /// still on the 1-5 CHECK (migration 013 not applied) that is refused with a
    /// message instead, because the store has nowhere to keep the note.
    /// </summary>
    /// <param name="uiPriority">The grid row's priority as shown. In the gap after a priority pick and
    /// before its upsert lands the row has P1-P5 but no meeting row yet: that note is kept, on an entry at
    /// the shown priority (the upsert's reload then overlays it, Round 52f), never refused.</param>
    public void QueueProjectNotesSaveFromUi(string wbs1, string notes, int uiPriority = 0)
    {
        var selection = SelectedMeeting;
        if (selection == null || !IsCurrentMeeting || string.IsNullOrWhiteSpace(wbs1)) return;

        var hasMeetingRow = CurrentProjects.Any(p => string.Equals(p.Wbs1, wbs1, StringComparison.OrdinalIgnoreCase));
        if (!hasMeetingRow)
        {
            var prioritised = Kor.Operations.PMTools.PmToolsViewModel.IsPrioritised(uiPriority);
            if (!prioritised && !_store.AllowsNotesWithoutPriority)
            {
                MeetingError = NotesNeedPriorityMessage;
                return;
            }
            if (string.IsNullOrWhiteSpace(notes)) return;   // nothing to keep yet
            _rowsNotYetRead[wbs1] = selection.Id;          // C04: kept through a re-read until the store has it
            CurrentProjects.Add(new WorkloadMeetingProject
            {
                MeetingId = selection.Id, Wbs1 = wbs1, Priority = prioritised ? uiPriority : 0, Notes = notes,
            });
        }

        var boardRow = PriorityProjects.FirstOrDefault(p => string.Equals(p.Wbs1, wbs1, StringComparison.OrdinalIgnoreCase));
        if (boardRow != null)
        {
            // Suppress the board row's NotesChanged relay — it would schedule a
            // duplicate save of the same value through OnProjectNotesChanged.
            _suppressProjectNotesRelay = true;
            try { boardRow.Notes = notes ?? string.Empty; }
            finally { _suppressProjectNotesRelay = false; }
        }

        ScheduleProjectNotesSave(selection.Id, wbs1, notes ?? string.Empty);
    }

    private void ScheduleProjectNotesSave(Guid meetingId, string wbs1, string notes)
    {
        // Keep the canonical in-memory copy fresh so any board-row rebuild
        // (SyncMeetingPrioritiesToRows / RefreshPriorityProjects re-project
        // from CurrentProjects) carries the latest text instead of the last
        // DB read. Caller is always on the UI thread (TextBox/row setters).
        var current = CurrentProjects.FirstOrDefault(p => string.Equals(p.Wbs1, wbs1, StringComparison.OrdinalIgnoreCase));
        if (current != null) current.Notes = notes;

        ProjectNotesUpdated?.Invoke(wbs1, notes);

        var version = _projectNotesVersions.AddOrUpdate(wbs1, 1, (_, v) => v + 1);
        _pendingProjectNotes[wbs1] = (meetingId, notes, version);   // C03: a flush can send it early

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(600), _disposeCts.Token).ConfigureAwait(false);
                // Fast path only: the check that counts is TryClaimProjectNoteSave below, under the gate.
                if (!_projectNotesVersions.TryGetValue(wbs1, out var currentVersion) || currentVersion != version) return;
                // Guard against saving to a deleted meeting (debounce timer can fire after deletion).
                // Meetings is a UI-thread ObservableCollection — read via dispatcher.
                var meetingExists = await _dispatcher.InvokeAsync(() => Meetings.Any(m => m.Id == meetingId));
                if (!meetingExists)
                {
                    _logger.LogWarning("Skipping project notes save — meeting {MeetingId} no longer exists.", meetingId);
                    _pendingProjectNotes.TryRemove(new System.Collections.Generic.KeyValuePair<string, (Guid, string, int)>(wbs1, (meetingId, notes, version)));
                    return;
                }
                var claim = TryClaimProjectNoteSave(wbs1, version);
                if (claim is null) return;   // edited again or flushed meanwhile
                bool saved;
                try
                {
                    saved = await SaveProjectNoteNowAsync(meetingId, wbs1, notes, version, _disposeCts.Token).ConfigureAwait(false);
                }
                finally
                {
                    _projectNoteSavesInFlight.TryRemove(claim.Task, out _);
                    claim.TrySetResult();
                }
                if (!saved)
                {
                    await HandleStaleMeetingRejectionAsync($"notes on {wbs1}").ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                MeetingError = "Failed to save project notes.";
                _logger.LogError(ex, "Failed to save project notes for {Wbs1} in meeting {MeetingId}.", wbs1, meetingId);
            }
        });
    }

    // Round 52h: the board's interactive sort headers were removed with the
    // board. The priority rows (now feeding the orphan panel + export) keep a
    // stable, sensible order: priority first, then project name.
    private static System.Collections.Generic.IEnumerable<WorkloadMeetingProjectRow> ApplySortOrder(
        System.Collections.Generic.IEnumerable<WorkloadMeetingProjectRow> rows)
        => rows.OrderBy(r => r.Priority).ThenBy(r => r.ProjectName);

    public async Task ForceSaveAllAsync(CancellationToken ct = default)
    {
        // Round 52k (review): capture the selected meeting AND its priority rows
        // in ONE UI-thread hop. SelectedMeeting and PriorityProjects are both
        // mutated only on the dispatcher, so a single Invoke gives a consistent
        // pair. The previous code read selection first, then rows after an
        // await — a meeting switch in between (e.g. a window reopened against
        // this shared singleton VM while a prior close-flush was still running)
        // could pair one meeting's id with another meeting's rows and write
        // notes into the wrong meeting.
        var (selectionId, rows) = await _dispatcher.InvokeAsync<(Guid, List<WorkloadMeetingProjectRow>?)>(() =>
            SelectedMeeting != null && IsCurrentMeeting
                ? (SelectedMeeting.Id, PriorityProjects.ToList())
                : (Guid.Empty, null));

        if (rows is null) return;

        await FlushPendingNotesSaveAsync(selectionId).ConfigureAwait(false);
        foreach (var row in rows)
        {
            if (!await _store.SaveProjectNotesAsync(selectionId, row.Wbs1, row.Notes, ct).ConfigureAwait(false))
            {
                // Every remaining row targets the same meeting and would be refused too, so
                // stop here and report once rather than once per project.
                await HandleStaleMeetingRejectionAsync("notes").ConfigureAwait(false);
                return;
            }
        }
    }

    public async Task DeleteMeetingAsync()
    {
        var meeting = SelectedMeeting;
        if (meeting == null) return;

        await RunBusyAsync(async () =>
        {
            ActivityText = "Deleting\u2026";
            MeetingError = null;
            try
            {
                // Fresh user action — advance the generation so any in-flight async loads are dropped.
                var gen = System.Threading.Interlocked.Increment(ref _meetingSelectionGeneration);

                await _store.DeleteMeetingAsync(meeting.Id, _disposeCts.Token).ConfigureAwait(false);

                int nextIndex = 0;
                await _dispatcher.InvokeAsync(() =>
                {
                    var idx = Meetings.IndexOf(meeting);
                    Meetings.Remove(meeting);
                    nextIndex = Meetings.Count == 0 ? -1 : Math.Min(idx, Meetings.Count - 1);
                });

                if (nextIndex < 0)
                {
                    await ApplyMeetingSelectionAsync(null, Array.Empty<WorkloadMeetingProject>(), gen).ConfigureAwait(false);
                }
                else
                {
                    WorkloadMeeting? next = null;
                    await _dispatcher.InvokeAsync(() => next = Meetings[nextIndex]);
                    var projects = await _store.GetProjectsForMeetingAsync(next!.Id, _disposeCts.Token).ConfigureAwait(false);
                    await ApplyMeetingSelectionAsync(next, projects, gen).ConfigureAwait(false);
                }
            }
            catch (Exception ex)
            {
                MeetingError = "Failed to delete meeting.";
                _logger.LogError(ex, "Failed to delete workload meeting {MeetingId}.", meeting.Id);
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
    }

    private async Task SaveMeetingAsync()
    {
        await RunBusyAsync(async () =>
        {
            ActivityText = "Saving\u2026";
            MeetingError = null;
            try
            {
                await ForceSaveAllAsync(_disposeCts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex)
            {
                MeetingError = "Failed to save meeting.";
                _logger.LogError(ex, "Failed to force-save workload meeting.");
            }
        }).ConfigureAwait(false);
        ActivityText = string.Empty;
    }

    private async Task ApplyMeetingSelectionAsync(WorkloadMeeting? meeting, System.Collections.Generic.IEnumerable<WorkloadMeetingProject> projects, long gen)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            // Stale-result fence: if another selection / create / delete has advanced the generation
            // since this async load started, drop the result instead of overwriting the UI state.
            if (System.Threading.Interlocked.Read(ref _meetingSelectionGeneration) != gen) return;

            _suppressMeetingNotesSave = true;
            try
            {
                if (!ReferenceEquals(_selectedMeeting, meeting))
                {
                    _selectedMeeting = meeting;
                    OnPropertyChanged(nameof(SelectedMeeting));
                }

                ReplaceCurrentProjects(projects);

                // Round 39b (T2.001): refresh PriorityProjects so the meeting
                // window has data on first open without the capacity window's
                // sync handler. Basic projection; capacity window enriches if
                // it's also open.
                RefreshPriorityProjects();

                MeetingNotes = meeting?.Notes ?? string.Empty;
                if (meeting != null) SetMeetingUnread(false);
                OnPropertyChanged(nameof(IsCurrentMeeting));
                OnPropertyChanged(nameof(IsViewingPastMeeting));
                OnPropertyChanged(nameof(MeetingHeading));
            }
            finally
            {
                _suppressMeetingNotesSave = false;
            }
        });
    }

    private async Task RunBusyAsync(Func<Task> action)
    {
        await SetBusyStateAsync(increment: true).ConfigureAwait(false);
        try
        {
            await action().ConfigureAwait(false);
        }
        finally
        {
            await SetBusyStateAsync(increment: false).ConfigureAwait(false);
        }
    }

    private async Task SetBusyStateAsync(bool increment)
    {
        await _dispatcher.InvokeAsync(() =>
        {
            _busyCount += increment ? 1 : -1;
            if (_busyCount < 0)
            {
                _busyCount = 0;
            }

            IsBusy = _busyCount > 0;
        });
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));

    public void Dispose()
    {
        _disposeCts.Cancel();
        _disposeCts.Dispose();
    }
}

/// <summary>
/// Round 52: one toolbar chip — "P2 ×4" in the priority colour, from the one palette
/// (PmToolsViewModel.PriorityColorHex). Chips exist only for P1-P5.
/// </summary>
public sealed class WorkloadMeetingPriorityChip
{
    public int Priority { get; init; }
    public int Count { get; init; }
    public string Label => $"P{Priority} ×{Count}";
    public string ColorHex => Kor.Operations.PMTools.PmToolsViewModel.PriorityColorHex(Priority) ?? "Transparent";
}
