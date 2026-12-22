using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Kor.Operations.StandardDetails;
using Xunit;

namespace Kor.Operations.EngineeringTools.Tests.StandardDetails;

/// <summary>
/// The Details tab's thumbnails (Griffin, 16 Dec: 5-070 to 5-072). Covers: nothing is read before it is shown; four reads at a
/// time, the newest request first; requests scrolled past are dropped; a picture is kept, and the oldest is let go at the
/// limit; decoding at the size shown; a failed read is not called "no drawing"; the remembered choice; how many fit across.
/// Does not cover: the window (StandardDetailsLiveRenderTests opens it on the real catalogue). A same-class fault it would
/// NOT catch: a list that builds every tile at once, which the live test counts.
/// </summary>
public sealed class DetailThumbnailsTests
{
    [Fact]
    public void Four_are_read_at_a_time_newest_first_and_those_scrolled_past_are_dropped() => OnDispatcher(async () =>
    {
        var asked = new List<string>();
        var gates = new Dictionary<string, TaskCompletionSource<byte[]?>>();
        var pictures = new DetailThumbnails(number =>
        {
            lock (asked)
            {
                asked.Add(number);
                return (gates[number] = new TaskCompletionSource<byte[]?>()).Task;
            }
        });
        var ready = new List<string>();
        for (var i = 1; i <= 500; i++)
        {
            var number = i.ToString();
            Assert.Null(pictures.Get(number, 320, () => ready.Add(number), out var loading));
            Assert.Equal("Loading…", loading);
        }

        await Until(() => { lock (asked) return asked.Count == 4; });
        lock (asked) Assert.Equal(new[] { "1", "2", "3", "4" }, asked.OrderBy(int.Parse));
        for (var turn = 0; turn < 3000 && ready.Count < 404; turn++)
        {
            TaskCompletionSource<byte[]?>[] open;
            lock (asked) open = gates.Values.Where(x => !x.Task.IsCompleted).ToArray();
            foreach (var gate in open) gate.SetResult(null);
            await Task.Delay(10); // none may be open yet: the next four start on other threads
        }

        await Until(() => ready.Count == 404);
        lock (asked)
        {
            Assert.Equal(404, asked.Count); // the 4 under way and the newest 400: 5 to 100 were scrolled past
            Assert.DoesNotContain("100", asked);
            Assert.Contains("101", asked);
            Assert.Contains("500", asked.Skip(4).Take(4));
        }

        Assert.Null(pictures.Get("101", 320, () => { }, out var none)); // read last, so still kept
        Assert.Equal(DetailThumbnails.NoDrawing, none);
    });

    [Fact]
    public void A_picture_is_kept_at_the_size_shown_until_the_list_is_refreshed() => OnDispatcher(async () =>
    {
        var reads = 0;
        var note = "";
        var pictures = new DetailThumbnails(number => { Interlocked.Increment(ref reads); return number == "bad" ? throw new IOException("gone") : Task.FromResult<byte[]?>(Png(2400, 1200)); });
        async Task<BitmapSource?> Get(string number)
        {
            BitmapSource? picture = null;
            await Until(() => { picture = pictures.Get(number, 320, () => { }, out note); return note != "Loading…"; });
            return picture;
        }

        Assert.Equal(320, (await Get("a"))!.PixelWidth);
        var before = reads;
        await Get("a");
        Assert.Equal(before, reads);
        Assert.Null(await Get("bad"));
        Assert.Equal(DetailThumbnails.Unread, note);
        pictures.Clear();
        await Get("a");
        Assert.True(reads > before + 1);
    });

    /// <summary>Row 10472 W2 item 4: with Tools > Refresh gone, a picture that could not be read is asked for again at the window's minute
    /// (ForgetUnread); the ones read are kept and not read again.</summary>
    [Fact]
    public void A_picture_that_could_not_be_read_is_asked_for_again() => OnDispatcher(async () =>
    {
        var readsOfA = 0;
        var gone = true;
        var note = "";
        var pictures = new DetailThumbnails(number =>
        {
            if (number == "a") Interlocked.Increment(ref readsOfA);
            return number == "bad" && gone ? throw new IOException("gone") : Task.FromResult<byte[]?>(Png(2400, 1200));
        });
        async Task<BitmapSource?> Get(string number)
        {
            BitmapSource? picture = null;
            await Until(() => { picture = pictures.Get(number, 320, () => { }, out note); return note != "Loading…"; });
            return picture;
        }

        Assert.NotNull(await Get("a"));
        Assert.Null(await Get("bad"));
        Assert.Equal(DetailThumbnails.Unread, note);
        gone = false;                                   // the connection is back
        Assert.Null(await Get("bad"));                  // kept as unread until the minute
        Assert.Equal(1, pictures.ForgetUnread());       // the minute
        Assert.NotNull(await Get("bad"));               // read again, now with its picture
        var a = readsOfA;
        Assert.NotNull(await Get("a"));
        Assert.Equal(a, readsOfA);                      // a picture read is kept
        Assert.Equal(0, pictures.ForgetUnread());
    });

    [Theory]
    [InlineData(700, 220, 2)]
    [InlineData(1000, 140, 6)]
    [InlineData(300, 420, 1)]
    public void As_many_tiles_as_fit(double list, double tile, int across) => Assert.Equal(across, DetailsBrowser.TilesAcross(list, tile));

    /// <summary>Row 10472 W2 item 3: Thumbnails is the default for whoever has no view file (Griffin 2.2), and a saved choice - List
    /// (now Individual) included - is kept, so the new default never overrides it. A damaged file is the default.</summary>
    [Fact]
    public void The_choice_is_remembered_and_a_damaged_file_is_the_default()
    {
        var usual = StandardDetailsView.StatePath;
        StandardDetailsView.StatePath = Path.Combine(Path.GetTempPath(), $"kor-sd-view-{Guid.NewGuid():N}", "view.json");
        try
        {
            Assert.True(StandardDetailsView.Load().Thumbnails);
            new StandardDetailsView { Thumbnails = false, TileWidth = 9999 }.Save();
            Assert.False(StandardDetailsView.Load().Thumbnails);
            Assert.Equal(StandardDetailsView.LargestTile, StandardDetailsView.Load().TileWidth);
            File.WriteAllText(StandardDetailsView.StatePath, "{\"Thumbnails\":false,\"TileWidth\":220,\"SheetGroups\":{}}"); // as a file saved before this change
            Assert.False(StandardDetailsView.Load().Thumbnails);
            File.WriteAllText(StandardDetailsView.StatePath, "{");
            Assert.True(StandardDetailsView.Load().Thumbnails);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(StandardDetailsView.StatePath)!, recursive: true);
            StandardDetailsView.StatePath = usual;
        }
    }

    private static byte[] Png(int width, int height)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(width, height, 96, 96, PixelFormats.Gray8, null, new byte[width * height], width)));
        using var output = new MemoryStream();
        encoder.Save(output);
        return output.ToArray();
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++) await Task.Delay(10);
        Assert.True(done());
    }

    private static void OnDispatcher(Func<Task> test)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            var frame = new DispatcherFrame();
            async Task Run()
            {
                try { await test(); }
                catch (Exception ex) { failure = ex; }
                finally { frame.Continue = false; }
            }

            _ = Run(); // never faults: every exception is kept in failure, and the frame below waits for the finally
            if (failure is null) Dispatcher.PushFrame(frame);
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromMinutes(1)));
        Assert.True(failure is null, failure?.ToString());
    }
}
