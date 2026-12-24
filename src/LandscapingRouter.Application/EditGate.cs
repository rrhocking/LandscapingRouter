using System.Security.Cryptography;
using System.Text;

namespace LandscapingRouter.Application;

public enum UnlockResult
{
    Unlocked,
    WrongPassphrase,
    TooManyAttempts,

    /// <summary>No passphrase is set, so editing is switched off for everyone.</summary>
    NotConfigured
}

/// <summary>
/// The door in front of editing. One per browser session (a scoped service). It only opens when the typed text equals
/// the configured passphrase, stays open for a limited time, and slows down repeated wrong guesses.
/// </summary>
public sealed class EditGate
{
    /// <summary>How long an unlock lasts before the page asks for the passphrase again.</summary>
    public static readonly TimeSpan UnlockDuration = TimeSpan.FromMinutes(30);

    // Only a hash of the passphrase is kept here, and the comparison below always looks at every byte,
    // so how long it takes does not reveal how much of a guess was right.
    private readonly byte[]? expected;
    private readonly TimeProvider clock;
    private readonly AttemptLimiter session;
    private readonly AttemptLimiter global;
    private DateTimeOffset unlockedUntil = DateTimeOffset.MinValue;

    public EditGate(string? passphrase, TimeProvider clock, AttemptLimiter session, AttemptLimiter global)
    {
        expected = string.IsNullOrWhiteSpace(passphrase) ? null : Hash(passphrase);
        this.clock = clock;
        this.session = session;
        this.global = global;
    }

    public bool IsConfigured => expected is not null;

    public bool IsUnlocked => clock.GetUtcNow() < unlockedUntil;

    public DateTimeOffset UnlockedUntil => unlockedUntil;

    /// <summary>Tries the typed passphrase. <paramref name="wait"/> says how long to wait when there were too many tries.</summary>
    public UnlockResult TryUnlock(string? typed, out TimeSpan wait)
    {
        wait = TimeSpan.Zero;

        if (expected is null)
            return UnlockResult.NotConfigured;

        if (session.IsLocked(out var sessionWait) | global.IsLocked(out var globalWait))
        {
            wait = sessionWait > globalWait ? sessionWait : globalWait;
            return UnlockResult.TooManyAttempts;
        }

        if (CryptographicOperations.FixedTimeEquals(Hash(typed ?? ""), expected))
        {
            session.RecordSuccess();
            unlockedUntil = clock.GetUtcNow() + UnlockDuration;
            return UnlockResult.Unlocked;
        }

        session.RecordFailure();
        global.RecordFailure();
        return UnlockResult.WrongPassphrase;
    }

    public void Lock() => unlockedUntil = DateTimeOffset.MinValue;

    // Hashing first makes both sides the same length, whatever was typed.
    private static byte[] Hash(string text) => SHA256.HashData(Encoding.UTF8.GetBytes(text));
}
