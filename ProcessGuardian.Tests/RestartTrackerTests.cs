using ProcessGuardian;
using Xunit;

namespace ProcessGuardian.Tests;

public class RestartTrackerTests
{
    private static readonly DateTime Now = new(2026, 12, 3, 9, 0, 0);
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    [Fact]
    public void CrashLoop_EntersBackoff_EvenWhenEveryStartSucceeds()
    {
        // 회귀: 예전에는 Process.Start 성공 때마다 실패 횟수를 0으로 되돌려,
        // 시작 직후 죽는 앱을 감시 주기마다 영원히 다시 실행했다.
        var tracker = new RestartTracker();

        Assert.False(tracker.RecordRestartAttempt(Now, Interval));
        Assert.False(tracker.RecordRestartAttempt(Now, Interval));
        Assert.True(tracker.RecordRestartAttempt(Now, Interval));

        Assert.True(tracker.IsBackingOff);
        Assert.Equal(Now + TimeSpan.FromSeconds(30), tracker.NextCheckTime);
    }

    [Fact]
    public void ObservedRunning_ResetsCounter()
    {
        var tracker = new RestartTracker();
        tracker.RecordRestartAttempt(Now, Interval);
        tracker.RecordRestartAttempt(Now, Interval);
        tracker.RecordRunning();

        Assert.Equal(0, tracker.ConsecutiveRestarts);
        Assert.False(tracker.RecordRestartAttempt(Now, Interval));
        Assert.False(tracker.IsBackingOff);
    }

    [Fact]
    public void Backoff_SkipsChecksUntilNextCheckTime()
    {
        var tracker = new RestartTracker();
        for (int i = 0; i < RestartTracker.BackoffThreshold; i++) tracker.RecordRestartAttempt(Now, Interval);

        Assert.True(tracker.ShouldSkipCheck(Now + TimeSpan.FromSeconds(29)));
        Assert.False(tracker.ShouldSkipCheck(Now + TimeSpan.FromSeconds(30)));
    }

    [Fact]
    public void FailingAgainAfterBackoff_ExtendsBackoff_WithoutReannouncing()
    {
        var tracker = new RestartTracker();
        for (int i = 0; i < RestartTracker.BackoffThreshold; i++) tracker.RecordRestartAttempt(Now, Interval);

        var later = Now + TimeSpan.FromSeconds(30);
        Assert.False(tracker.RecordRestartAttempt(later, Interval));
        Assert.True(tracker.IsBackingOff);
        Assert.Equal(later + TimeSpan.FromSeconds(30), tracker.NextCheckTime);
    }

    [Fact]
    public void Reset_ClearsBackoff()
    {
        var tracker = new RestartTracker();
        for (int i = 0; i < RestartTracker.BackoffThreshold; i++) tracker.RecordRestartAttempt(Now, Interval);
        tracker.Reset();

        Assert.False(tracker.IsBackingOff);
        Assert.False(tracker.ShouldSkipCheck(Now));
        Assert.Equal(0, tracker.ConsecutiveRestarts);
    }
}
