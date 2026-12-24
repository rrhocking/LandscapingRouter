using LandscapingRouter.Application;

namespace LandscapingRouter.Tests;

public class AttemptLimiterTests
{
    private static AttemptLimiter Make(TestClock clock) =>
        new(clock, freeAttempts: 5, baseDelay: TimeSpan.FromSeconds(30), maxDelay: TimeSpan.FromMinutes(10));

    [Fact]
    public void The_first_wrong_tries_are_free()
    {
        var limiter = Make(new TestClock());

        for (var i = 0; i < 4; i++)
        {
            limiter.RecordFailure();
            Assert.False(limiter.IsLocked(out _));
        }
    }

    [Fact]
    public void After_the_free_tries_each_wrong_try_doubles_the_wait()
    {
        var clock = new TestClock();
        var limiter = Make(clock);

        for (var i = 0; i < 5; i++) limiter.RecordFailure();
        Assert.True(limiter.IsLocked(out var first));
        Assert.Equal(TimeSpan.FromSeconds(30), first);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.False(limiter.IsLocked(out _));

        limiter.RecordFailure();
        Assert.True(limiter.IsLocked(out var second));
        Assert.Equal(TimeSpan.FromSeconds(60), second);
    }

    [Fact]
    public void The_wait_never_grows_past_the_ceiling()
    {
        var limiter = Make(new TestClock());

        for (var i = 0; i < 500; i++) limiter.RecordFailure();

        Assert.True(limiter.IsLocked(out var wait));
        Assert.Equal(TimeSpan.FromMinutes(10), wait);
    }

    [Fact]
    public void A_right_try_clears_the_count()
    {
        var limiter = Make(new TestClock());
        for (var i = 0; i < 5; i++) limiter.RecordFailure();

        limiter.RecordSuccess();

        Assert.False(limiter.IsLocked(out _));
    }
}

public class EditGateTests
{
    private const string Secret = "correct horse battery staple";

    private static AttemptLimiter Session(TestClock clock) =>
        new(clock, freeAttempts: 5, baseDelay: TimeSpan.FromSeconds(30), maxDelay: TimeSpan.FromMinutes(10));

    private static AttemptLimiter Global(TestClock clock, int free = 30) =>
        new(clock, freeAttempts: free, baseDelay: TimeSpan.FromMinutes(1), maxDelay: TimeSpan.FromMinutes(15));

    private static EditGate Make(string? passphrase, TestClock clock, AttemptLimiter? global = null) =>
        new(passphrase, clock, Session(clock), global ?? Global(clock));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void With_no_passphrase_set_editing_stays_locked_for_everyone(string? configured)
    {
        var gate = Make(configured, new TestClock());

        Assert.False(gate.IsConfigured);
        Assert.Equal(UnlockResult.NotConfigured, gate.TryUnlock("", out _));
        Assert.Equal(UnlockResult.NotConfigured, gate.TryUnlock(null, out _));
        Assert.Equal(UnlockResult.NotConfigured, gate.TryUnlock(configured, out _));
        Assert.False(gate.IsUnlocked);
    }

    [Fact]
    public void The_right_passphrase_unlocks_for_a_limited_time()
    {
        var clock = new TestClock();
        var gate = Make(Secret, clock);

        Assert.False(gate.IsUnlocked);
        Assert.Equal(UnlockResult.Unlocked, gate.TryUnlock(Secret, out _));
        Assert.True(gate.IsUnlocked);

        clock.Advance(EditGate.UnlockDuration - TimeSpan.FromSeconds(1));
        Assert.True(gate.IsUnlocked);

        clock.Advance(TimeSpan.FromSeconds(2));
        Assert.False(gate.IsUnlocked);
    }

    [Fact]
    public void Locking_closes_it_at_once()
    {
        var gate = Make(Secret, new TestClock());
        gate.TryUnlock(Secret, out _);

        gate.Lock();

        Assert.False(gate.IsUnlocked);
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Correct horse battery staple")]   // the passphrase is case sensitive
    [InlineData("correct horse battery staple ")]  // and exact
    [InlineData("correct horse battery")]
    public void Anything_else_is_turned_down(string? typed)
    {
        var gate = Make(Secret, new TestClock());

        Assert.Equal(UnlockResult.WrongPassphrase, gate.TryUnlock(typed, out _));
        Assert.False(gate.IsUnlocked);
    }

    [Fact]
    public void After_five_wrong_tries_even_the_right_passphrase_has_to_wait()
    {
        var clock = new TestClock();
        var gate = Make(Secret, clock);

        for (var i = 0; i < 5; i++)
            Assert.Equal(UnlockResult.WrongPassphrase, gate.TryUnlock("nope", out _));

        Assert.Equal(UnlockResult.TooManyAttempts, gate.TryUnlock(Secret, out var wait));
        Assert.Equal(TimeSpan.FromSeconds(30), wait);
        Assert.False(gate.IsUnlocked);

        clock.Advance(TimeSpan.FromSeconds(31));
        Assert.Equal(UnlockResult.Unlocked, gate.TryUnlock(Secret, out _));
    }

    [Fact]
    public void Each_further_wrong_try_makes_the_wait_longer()
    {
        var clock = new TestClock();
        var gate = Make(Secret, clock);
        for (var i = 0; i < 5; i++) gate.TryUnlock("nope", out _);
        clock.Advance(TimeSpan.FromSeconds(31));

        Assert.Equal(UnlockResult.WrongPassphrase, gate.TryUnlock("nope", out _));

        Assert.Equal(UnlockResult.TooManyAttempts, gate.TryUnlock(Secret, out var wait));
        Assert.Equal(TimeSpan.FromSeconds(60), wait);
    }

    [Fact]
    public void A_right_try_resets_the_count_for_that_session()
    {
        var gate = Make(Secret, new TestClock());
        for (var i = 0; i < 4; i++) gate.TryUnlock("nope", out _);
        Assert.Equal(UnlockResult.Unlocked, gate.TryUnlock(Secret, out _));

        for (var i = 0; i < 5; i++)
            Assert.Equal(UnlockResult.WrongPassphrase, gate.TryUnlock("nope", out _));
    }

    [Fact]
    public void Opening_new_sessions_does_not_get_around_the_limit_for_the_whole_site()
    {
        var clock = new TestClock();
        var global = Global(clock, free: 3);

        // Three guesses from three different "browsers", each a fresh session.
        for (var i = 0; i < 3; i++)
            Assert.Equal(UnlockResult.WrongPassphrase, Make(Secret, clock, global).TryUnlock("nope", out _));

        var fourthSession = Make(Secret, clock, global);
        Assert.Equal(UnlockResult.TooManyAttempts, fourthSession.TryUnlock(Secret, out var wait));
        Assert.Equal(TimeSpan.FromMinutes(1), wait);
    }
}
