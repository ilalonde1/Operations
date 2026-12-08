#nullable enable
using System;
using System.Threading.Tasks;
using System.Windows.Threading;

namespace Kor.Operations.StandardDetails;

/// <summary>
/// The Standard Details list filters as the user types (the 8 Dec walk: it filtered only on Enter, and nothing said so).
/// Each keystroke restarts a short timer on the UI thread; when typing pauses, the list is searched once with what the
/// box then holds. Enter still searches at once. A query the list was already loaded with is not searched again, so a
/// box set by code (a jump to a detail clears it, then loads) does not fire a second load behind that one's back.
///
/// Covers: the debounce (several keystrokes, one search, with the last text), skipping a query already loaded, and Enter
/// searching at once. Does not cover: the database read itself, or a search still running when the next one starts (the
/// window's own load generation drops the stale result). A same-class fault it would NOT catch: a caller that changes the
/// list's query without calling <see cref="Loaded"/>, which then re-searches once after the pause.
/// </summary>
internal sealed class SearchAsYouType
{
    internal static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(350);

    private readonly DispatcherTimer _timer;
    private readonly Func<string> _readQuery;
    private readonly Func<Task> _search;
    private string? _loadedQuery;

    internal SearchAsYouType(TimeSpan delay, Func<string> readQuery, Func<Task> search, Dispatcher dispatcher)
    {
        _readQuery = readQuery ?? throw new ArgumentNullException(nameof(readQuery));
        _search = search ?? throw new ArgumentNullException(nameof(search));
        _timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = delay };
        // An async event handler. The search (LoadDocumentsUiAsync) reports its own database failures in the window; anything
        // else it throws goes to the app's DispatcherUnhandledException handler, which logs it, shows it and, for anything not
        // fatal (UnhandledExceptionPolicy), lets the app continue - the same path an Enter search takes; never silent here.
        _timer.Tick += async (_, _) =>
        {
            _timer.Stop();
            await SearchIfChangedAsync();
        };
    }

    /// <summary>The box changed: search once typing pauses.</summary>
    internal void TextChanged()
    {
        _timer.Stop();
        _timer.Start();
    }

    /// <summary>Enter: search now, whatever was loaded before.</summary>
    internal Task NowAsync()
    {
        _timer.Stop();
        return _search();
    }

    /// <summary>The list has just been loaded with this query, by whatever loaded it.</summary>
    internal void Loaded(string query) => _loadedQuery = Normalise(query);

    internal bool Pending => _timer.IsEnabled;

    private Task SearchIfChangedAsync()
        => string.Equals(Normalise(_readQuery()), _loadedQuery, StringComparison.Ordinal) ? Task.CompletedTask : _search();

    private static string Normalise(string? query) => (query ?? string.Empty).Trim();
}
