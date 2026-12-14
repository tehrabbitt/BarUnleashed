// SPDX-License-Identifier: GPL-3.0-or-later
using System.Net;
using BarUnleashed.Automation.Notifications;
using BarUnleashed.Core.Api;
using BarUnleashed.Core.Draw;

namespace BarUnleashed.Automation.Tests;

public class PresenterTests
{
    private static (NotificationPresenter P, FakeBar Bar, ManualClock Clock) Create(PresenterOptions? o = null, Func<IBusyBarClient?>? provider = null)
    {
        var bar = new FakeBar();
        var clock = new ManualClock();
        var options = o ?? new PresenterOptions { MinDrawInterval = TimeSpan.Zero };
        var p = new NotificationPresenter(provider ?? (() => bar), options, clock, new SnapshotTimerSessionProbe(clock, TimeSpan.Zero));
        return (p, bar, clock);
    }

    private static string? TextOf(DrawRequest? d) =>
        d?.Elements.OfType<TextElement>().FirstOrDefault(e => e.Id == NotificationRenderer.TextId || e.Id == NotificationRenderer.TitleId)?.Text;

    [Fact]
    public async Task Shows_notification_with_app_name_and_priority()
    {
        var (p, bar, _) = Create();
        var r = p.Enqueue(new BarNotification { Text = "Hello", Icon = "bell" });
        Assert.Equal(EnqueueStatus.Queued, r.Status);
        await p.TickAsync();
        Assert.Single(bar.Draws);
        Assert.Equal("barunleashed", bar.LastDraw!.ApplicationName);
        Assert.Equal(60, bar.LastDraw.Priority);
        Assert.Equal("Hello", TextOf(bar.LastDraw));
        Assert.Contains(bar.LastDraw.Elements, e => e is XpmBitmapElement);
        Assert.Equal(r.Id, p.GetStatus().ActiveId);
        Assert.Equal(NotificationState.Showing, p.GetQueue()[0].State);
    }

    [Fact]
    public async Task Higher_priority_preempts_and_lower_resumes_with_remaining_time()
    {
        var (p, bar, clock) = Create();
        p.Enqueue(new BarNotification { Id = "low", Text = "low", Priority = 10, Duration = 10 });
        await p.TickAsync();
        clock.Advance(TimeSpan.FromSeconds(4));
        p.Enqueue(new BarNotification { Id = "high", Text = "high", Priority = 90, Duration = 5 });
        await p.TickAsync();
        Assert.Equal("high", TextOf(bar.LastDraw));

        clock.Advance(TimeSpan.FromSeconds(5));
        await p.TickAsync();
        Assert.Equal("low", TextOf(bar.LastDraw));
        var low = p.GetQueue().Single();
        Assert.Equal(clock.UtcNow + TimeSpan.FromSeconds(6), low.EndsAt);

        clock.Advance(TimeSpan.FromSeconds(6));
        await p.TickAsync();
        Assert.Empty(p.GetQueue());
        Assert.Contains(bar.Clears, c => c.Ids is null && c.App == "barunleashed");
    }

    [Fact]
    public async Task Equal_priority_waits_its_turn()
    {
        var (p, bar, clock) = Create();
        p.Enqueue(new BarNotification { Text = "first", Duration = 5 });
        await p.TickAsync();
        p.Enqueue(new BarNotification { Text = "second", Duration = 5 });
        await p.TickAsync();
        Assert.Equal("first", TextOf(bar.LastDraw));
        clock.Advance(TimeSpan.FromSeconds(5));
        await p.TickAsync();
        Assert.Equal("second", TextOf(bar.LastDraw));
    }

    [Fact]
    public async Task Replace_by_id_updates_in_place()
    {
        var (p, bar, _) = Create();
        p.Enqueue(new BarNotification { Id = "build", Text = "running" });
        await p.TickAsync();
        var r = p.Enqueue(new BarNotification { Id = "build", Text = "passed" });
        Assert.Equal(EnqueueStatus.Replaced, r.Status);
        await p.TickAsync();
        Assert.Single(p.GetQueue());
        Assert.Equal("passed", TextOf(bar.LastDraw));
        Assert.Equal(2, bar.Draws.Count);
    }

    [Fact]
    public async Task Dismiss_clears_the_bar()
    {
        var (p, bar, _) = Create();
        p.Enqueue(new BarNotification { Id = "x", Text = "x", Duration = 0 });
        await p.TickAsync();
        Assert.True(p.Dismiss("x"));
        Assert.False(p.Dismiss("x"));
        await p.TickAsync();
        Assert.Contains(bar.Clears, c => c.Ids is null);
        Assert.Null(p.GetStatus().ActiveId);
    }

    [Fact]
    public async Task Clear_removes_everything()
    {
        var (p, bar, _) = Create();
        p.Enqueue(new BarNotification { Text = "a" });
        p.Enqueue(new BarNotification { Text = "b" });
        await p.TickAsync();
        Assert.Equal(2, p.Clear());
        await p.TickAsync();
        Assert.Empty(p.GetQueue());
        Assert.Contains(bar.Clears, c => c.Ids is null);
    }

    [Fact]
    public async Task Waiting_message_expires_by_ttl()
    {
        var (p, bar, clock) = Create();
        p.Enqueue(new BarNotification { Text = "sticky", Duration = 0, Priority = 90 });
        p.Enqueue(new BarNotification { Text = "short lived", Ttl = 5 });
        await p.TickAsync();
        clock.Advance(TimeSpan.FromSeconds(6));
        await p.TickAsync();
        Assert.Single(p.GetQueue());
        Assert.DoesNotContain(bar.Draws, d => TextOf(d) == "short lived");
    }

    [Fact]
    public async Task Timer_session_hold_keeps_queue_and_starts_duration_on_display()
    {
        var (p, bar, clock) = Create();
        bar.TimerActive = true;
        p.Enqueue(new BarNotification { Text = "later", Duration = 10 });
        await p.TickAsync();
        Assert.Empty(bar.Draws);
        Assert.True(p.GetStatus().HeldByTimer);
        Assert.Equal(NotificationState.Held, p.GetQueue()[0].State);

        clock.Advance(TimeSpan.FromMinutes(2));
        bar.TimerActive = false;
        await p.TickAsync();
        Assert.Equal("later", TextOf(bar.LastDraw));
        Assert.False(p.GetStatus().HeldByTimer);
        Assert.Equal(clock.UtcNow + TimeSpan.FromSeconds(10), p.GetQueue()[0].EndsAt);
    }

    [Fact]
    public async Task Timer_session_drop_policy_drops_timed_but_keeps_sticky()
    {
        var (p, bar, _) = Create(new PresenterOptions { TimerPolicy = TimerSessionPolicy.Drop, MinDrawInterval = TimeSpan.Zero });
        bar.TimerActive = true;
        p.Enqueue(new BarNotification { Text = "timed" });
        p.Enqueue(new BarNotification { Id = "call", Text = "ON CALL", Duration = 0 });
        await p.TickAsync();
        var q = p.GetQueue();
        Assert.Single(q);
        Assert.Equal("call", q[0].Id);
        Assert.Equal(EnqueueStatus.Dropped, p.Enqueue(new BarNotification { Text = "another" }).Status);
    }

    [Fact]
    public async Task Timer_hint_overrides_polling()
    {
        var (p, bar, _) = Create();
        p.SetTimerSessionHint(true);
        p.Enqueue(new BarNotification { Text = "x" });
        await p.TickAsync();
        Assert.Empty(bar.Draws);
        Assert.Equal(0, bar.SnapshotReads);
        p.SetTimerSessionHint(false);
        await p.TickAsync();
        Assert.Single(bar.Draws);
    }

    [Fact]
    public async Task Refusal_by_another_app_is_reported_and_retried()
    {
        var (p, bar, clock) = Create();
        bar.DrawFault = _ => new BusyBarApiException(HttpStatusCode.Conflict, "Not drawn due to low priority", null, "POST", "/api/display/draw");
        p.Enqueue(new BarNotification { Text = "x" });
        await p.TickAsync();
        var st = p.GetStatus();
        Assert.True(st.HeldByPriority);
        Assert.NotNull(st.LastError);
        bar.DrawFault = null;
        clock.Advance(TimeSpan.FromSeconds(6));
        await p.TickAsync();
        Assert.Single(bar.Draws);
        Assert.False(p.GetStatus().HeldByPriority);
    }

    [Fact]
    public async Task Bad_request_drops_the_message()
    {
        var (p, bar, _) = Create();
        bar.DrawFault = _ => new BusyBarApiException(HttpStatusCode.BadRequest, "elements[0].x invalid", null, "POST", "/api/display/draw");
        p.Enqueue(new BarNotification { Text = "x" });
        await p.TickAsync();
        Assert.Empty(p.GetQueue());
        Assert.Contains("rejected", p.GetStatus().LastError);
    }

    [Fact]
    public void Rate_limit_and_queue_length()
    {
        var (p, _, _) = Create(new PresenterOptions { MaxPerMinute = 3, MaxQueueLength = 10 });
        for (var i = 0; i < 3; i++) Assert.True(p.Enqueue(new BarNotification { Text = "x" }).Accepted);
        Assert.Equal(EnqueueStatus.RateLimited, p.Enqueue(new BarNotification { Text = "x" }).Status);

        var (q, _, _) = Create(new PresenterOptions { MaxPerMinute = 100, MaxQueueLength = 2 });
        q.Enqueue(new BarNotification { Text = "a" });
        q.Enqueue(new BarNotification { Text = "b" });
        Assert.Equal(EnqueueStatus.QueueFull, q.Enqueue(new BarNotification { Text = "c" }).Status);
    }

    [Fact]
    public void Invalid_notifications_are_rejected()
    {
        var (p, _, _) = Create();
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification()).Status);
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification { Text = "x", Icon = "nope" }).Status);
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification { Text = "x", Color = "#12" }).Status);
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification { Text = "x", Id = "bad id!" }).Status);
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification { Text = "x", Image = "bm90IGEgcG5n" }).Status);
        Assert.Equal(EnqueueStatus.Invalid, p.Enqueue(new BarNotification { Text = "x", Sound = "../evil" }).Status);
    }

    [Fact]
    public async Task Survives_disconnect_and_redraws_on_new_device()
    {
        FakeBar? current = null;
        var (p, _, clock) = Create(provider: () => current);
        p.Enqueue(new BarNotification { Id = "s", Text = "persist", Duration = 0 });
        await p.TickAsync();
        Assert.False(p.GetStatus().Connected);
        Assert.Single(p.GetQueue());

        var first = new FakeBar();
        current = first;
        await p.TickAsync();
        Assert.Single(first.Draws);

        first.Offline = true;
        clock.Advance(TimeSpan.FromSeconds(40));
        await p.TickAsync();
        Assert.NotNull(p.GetStatus().LastError);

        var second = new FakeBar();
        current = second;
        clock.Advance(TimeSpan.FromSeconds(6));
        await p.TickAsync();
        Assert.Single(second.Draws);
        Assert.Equal("persist", TextOf(second.LastDraw));
    }

    [Fact]
    public async Task Stale_elements_are_removed_when_the_next_message_has_fewer()
    {
        var (p, bar, clock) = Create();
        p.Enqueue(new BarNotification { Title = "T", Text = "with icon", Icon = "bell", Duration = 2 });
        await p.TickAsync();
        p.Enqueue(new BarNotification { Text = "plain", Duration = 2 });
        clock.Advance(TimeSpan.FromSeconds(2));
        await p.TickAsync();
        var partial = bar.Clears.Single(c => c.Ids is not null);
        Assert.Contains(NotificationRenderer.IconId, partial.Ids!);
        Assert.Contains(NotificationRenderer.TitleId, partial.Ids!);
        Assert.DoesNotContain(NotificationRenderer.TextId, partial.Ids!);
    }

    [Fact]
    public async Task Restore_callback_runs_when_queue_empties()
    {
        var restored = 0;
        var (p, _, clock) = Create(new PresenterOptions
        {
            MinDrawInterval = TimeSpan.Zero,
            EndBehavior = EndBehavior.Restore,
            RestoreAsync = (_, _) => { restored++; return Task.CompletedTask; },
        });
        p.Enqueue(new BarNotification { Text = "x", Duration = 1 });
        await p.TickAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        await p.TickAsync();
        Assert.Equal(1, restored);
    }

    [Fact]
    public async Task Sticky_lease_is_renewed_without_repeating_led_or_sound()
    {
        var (p, bar, clock) = Create(new PresenterOptions { MinDrawInterval = TimeSpan.Zero, Lease = TimeSpan.FromSeconds(60) });
        p.Enqueue(new BarNotification { Text = "ON CALL", Duration = 0, Led = "red", Sound = "calendar_event_starts" });
        await p.TickAsync();
        Assert.Equal(60, bar.LastDraw!.Elements[0].Timeout);
        Assert.Equal("#FC1100FF", bar.LastDraw.LedNotificationColor);
        Assert.Single(bar.Plays);
        Assert.Equal("shared/calendar_event_starts.snd", bar.Plays[0].StockPath);

        clock.Advance(TimeSpan.FromSeconds(29));
        await p.TickAsync();
        Assert.Single(bar.Draws);
        clock.Advance(TimeSpan.FromSeconds(2));
        await p.TickAsync();
        Assert.Equal(2, bar.Draws.Count);
        Assert.Null(bar.LastDraw.LedNotificationColor);
        Assert.Single(bar.Plays);
    }

    [Fact]
    public async Task Timed_message_uses_short_device_timeout()
    {
        var (p, bar, _) = Create();
        p.Enqueue(new BarNotification { Text = "x", Duration = 5 });
        await p.TickAsync();
        Assert.All(bar.LastDraw!.Elements, e => Assert.Equal(7, e.Timeout));
    }

    [Fact]
    public async Task Custom_image_is_uploaded_once_per_device()
    {
        var (p, bar, clock) = Create();
        var img = new PixelBuffer(32, 32);
        img.Clear(255, 0, 0, 255);
        var b64 = Convert.ToBase64String(PngEncoder.Encode(img));
        p.Enqueue(new BarNotification { Text = "a", Image = b64, Duration = 1 });
        p.Enqueue(new BarNotification { Text = "b", Image = b64, Duration = 1 });
        await p.TickAsync();
        clock.Advance(TimeSpan.FromSeconds(1));
        await p.TickAsync();
        Assert.Single(bar.Uploads);
        Assert.Equal("barunleashed", bar.Uploads[0].App);
        Assert.Equal(2, bar.Draws.Count);
        var image = bar.LastDraw!.Elements.OfType<ImageElement>().Single();
        Assert.Equal(bar.Uploads[0].File, image.Path);
    }

    [Fact]
    public async Task Background_loop_runs_and_stops_cleanly()
    {
        var bar = new FakeBar();
        await using var p = new NotificationPresenter(() => bar, new PresenterOptions { MinDrawInterval = TimeSpan.Zero });
        p.Start();
        p.Enqueue(new BarNotification { Text = "loop", Duration = 0 });
        for (var i = 0; i < 100 && bar.Draws.Count == 0; i++) await Task.Delay(20);
        Assert.NotEmpty(bar.Draws);
        await p.StopAsync();
        Assert.Contains(bar.Clears, c => c.Ids is null);
    }
}
