#nullable enable
using System;
using System.Windows;
using System.Windows.Controls;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// Build 3 (#156970, 18 Dec): every Reject asks why, and the reason is required. It is written where the history already reads: a
/// detail's into detail.PromoteDetail's @Basis (DetailHistory.Basis, shown in Registers > Reviews), a part's into
/// detail.PromoteComponent's @Basis (ComponentHistory), a document version's into dbo.ApprovalRecords.Comment. No db change. NOT shown
/// yet: no screen in the app reads ComponentHistory or ApprovalRecords, so a part's or a version's reason is kept but not shown.
/// A blank reason or Cancel rejects nothing.
/// </summary>
internal static class RejectReason
{
    /// <summary>The longest reason kept: @Basis is nvarchar(1000): the words before it (up to about 215 with a 150-character name) and 700 fit.</summary>
    internal const int MaxLength = 700;

    internal const string Caption = "Standard Details - Reason for rejecting";

    internal static string Question(string what) => $"Why is {what} rejected? A reason is required; it is kept in the history.";

    /// <summary>The reason as kept: trimmed, at most <see cref="MaxLength"/> characters; null when there is none (nothing is rejected).</summary>
    internal static string? Clean(string? typed)
    {
        var reason = typed?.Trim();
        if (string.IsNullOrEmpty(reason)) return null;
        return reason.Length > MaxLength ? reason[..MaxLength] : reason;
    }

    /// <summary>The @Basis of a rejection: who, where, and the reason.</summary>
    internal static string Basis(string where, string actor, string reason)
        => $"Set to rejected in {where} by {actor}. Reason: {reason}";

    /// <summary>The ApprovalRecords.Comment of a rejected document version.</summary>
    internal static string VersionComment(string reason) => $"Rejected from Operations module. Reason: {reason}";

    /// <summary>Asks for the reason over <paramref name="owner"/>; null when the person cancels or leaves it blank.</summary>
    internal static string? Ask(Window owner, string what)
    {
        var box = new TextBox
        {
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 90, MaxLength = MaxLength,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 8),
        };
        var reject = new Button { Content = "Reject", IsDefault = false, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsEnabled = false };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        box.TextChanged += (_, _) => reject.IsEnabled = Clean(box.Text) is not null;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(reject);
        buttons.Children.Add(cancel);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var text = new TextBlock { Text = Question(what), TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        panel.Children.Add(box);
        var dialog = new Window
        {
            Owner = owner, Title = Caption, Content = panel, Width = 480, Height = 260,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.CanResize,
        };
        reject.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => box.Focus();
        return dialog.ShowDialog() == true ? Clean(box.Text) : null;
    }
}
