#nullable enable
using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Kor.Operations.App.PMTools;

public sealed class WorkloadMeetingProjectRow : INotifyPropertyChanged
{
    private string _notes = string.Empty;

    public Guid MeetingId { get; set; }
    public string Wbs1 { get; set; } = string.Empty;
    public int Priority { get; set; }
    public string ProjectName { get; set; } = string.Empty;
    public string PmName { get; set; } = string.Empty;

    /// <summary>Row 8516 (Jim 29 Nov): the job's drafting manager, beside the PM in the top list.
    /// Named from the same grid row as <see cref="PmName"/>; empty when Deltek has none.</summary>
    public string DraftingManagerName { get; set; } = string.Empty;

    /// <summary>Spec R2/R4: the project's next deadline from Deltek Projects_Deadlines, or null
    /// when none is dated today or later. Set by WorkloadMeetingPanelViewModel.
    /// The XAML binds NextDeadline.DateText / NextDeadline.What, the record's own wording.</summary>
    public Kor.Operations.Financials.ProjectDeadline? NextDeadline { get; set; }

    /// <summary>Row 2442: deliverables dated in the past and never marked completed in Deltek.
    /// Shown beside the next deadline; never changes which deadline is next.</summary>
    public int PastNotCompletedCount { get; set; }

    public string PastNotCompletedText => Kor.Operations.Financials.ProjectDeadlines.PastNotCompletedText(PastNotCompletedCount);

    public string Notes
    {
        get => _notes;
        set
        {
            var v = value ?? string.Empty;
            if (_notes == v) return;
            _notes = v;
            OnPropertyChanged();
            NotesChanged?.Invoke(this);
        }
    }

    public string PriorityLabel => PriorityPalette.Label(Priority);   // D07: the one descriptor

    /// <summary>The chip colour from the one P1-P5 palette (PmToolsViewModel.PriorityColorHex).</summary>
    public string PriorityColorHex => Kor.Operations.PMTools.PmToolsViewModel.PriorityColorHex(Priority) ?? "Transparent";

    public event Action<WorkloadMeetingProjectRow>? NotesChanged;
    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
