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
        => TextPrompt.Ask(owner, Caption, Question(what), "Reject", MaxLength, multiline: true) is { } typed ? Clean(typed) : null;

    /// <summary>Row 10369: a proposal's Decline asks why the same way (required, kept: detail.DecideProposal's @Reason, shown to the proposer).</summary>
    internal const string DeclineCaption = "Standard Details - Reason for declining";

    internal static string DeclineQuestion(string what) => $"Why is {what} declined? A reason is required; the person who proposed it sees it.";

    /// <summary>Asks the reason a proposal is declined; null when the person cancels or leaves it blank.</summary>
    internal static string? AskDecline(Window owner, string what)
        => TextPrompt.Ask(owner, DeclineCaption, DeclineQuestion(what), "Decline", MaxLength, multiline: true) is { } typed ? Clean(typed) : null;
}

/// <summary>One line (or a few) of text asked over a window: the OK button is grey until something other than spaces is typed. Used by
/// Reject (its reason) and by sheet groups (a name).</summary>
internal static class TextPrompt
{
    /// <returns>What was typed, trimmed; null when the person cancels.</returns>
    internal static string? Ask(Window owner, string caption, string question, string okText, int maxLength, bool multiline = false, string initial = "")
    {
        var box = new TextBox
        {
            Text = initial, AcceptsReturn = multiline, TextWrapping = TextWrapping.Wrap, MinHeight = multiline ? 90 : 0, MaxLength = maxLength,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 8, 0, 8),
        };
        var ok = new Button { Content = okText, IsDefault = !multiline, MinWidth = 90, Margin = new Thickness(0, 0, 8, 0), IsEnabled = initial.Trim().Length > 0 };
        var cancel = new Button { Content = "Cancel", IsCancel = true, MinWidth = 90 };
        box.TextChanged += (_, _) => ok.IsEnabled = box.Text.Trim().Length > 0;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(ok);
        buttons.Children.Add(cancel);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(text, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(text);
        panel.Children.Add(buttons);
        panel.Children.Add(box);
        var dialog = new Window
        {
            Owner = owner, Title = caption, Content = panel, Width = 480, Height = multiline ? 260 : 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.CanResize,
        };
        ok.Click += (_, _) => dialog.DialogResult = true;
        dialog.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        return dialog.ShowDialog() == true ? box.Text.Trim() : null;
    }
}

/// <summary>A question with two answers, each on a button that says what it does (not Yes and No). The first answer is the one that loses
/// nothing: Enter, Esc and the window's own x all give it. Used by Compose Sheet before a set's instructions replace what was typed
/// (board row 10595).</summary>
internal static class EitherPrompt
{
    /// <summary>What the box shows, apart from its frame: built on its own so a test can picture it.</summary>
    internal static (FrameworkElement Content, Button First, Button Second) Build(string question, string first, string second)
    {
        var keep = new Button { Content = first, IsDefault = true, IsCancel = true, MinWidth = 130, Padding = new Thickness(10, 4, 10, 4), Margin = new Thickness(0, 0, 8, 0) };
        var other = new Button { Content = second, MinWidth = 130, Padding = new Thickness(10, 4, 10, 4) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        buttons.Children.Add(keep);
        buttons.Children.Add(other);
        var panel = new DockPanel { Margin = new Thickness(16) };
        var text = new TextBlock { Text = question, TextWrapping = TextWrapping.Wrap };
        DockPanel.SetDock(buttons, Dock.Bottom);
        panel.Children.Add(buttons);
        panel.Children.Add(text);
        return (panel, keep, other);
    }

    /// <returns>True for the first answer (also when the box is closed any other way); false only when the second button is clicked.</returns>
    internal static bool AskFirst(Window owner, string caption, string question, string first, string second)
    {
        var (content, _, other) = Build(question, first, second);
        var dialog = new Window
        {
            Title = caption, Content = content, Width = 480, SizeToContent = SizeToContent.Height,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
        };
        if (owner.IsLoaded) dialog.Owner = owner; // a window never shown cannot own one
        var tookSecond = false;
        other.Click += (_, _) =>
        {
            tookSecond = true;
            dialog.Close();
        };
        dialog.ShowDialog();
        return !tookSecond;
    }
}
