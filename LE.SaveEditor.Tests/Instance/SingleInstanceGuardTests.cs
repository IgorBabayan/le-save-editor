using LE.SaveEditor.Services.Instance;

namespace LE.SaveEditor.Tests.Instance;

/// <summary>
/// One editor per user: a second start finds the lock taken, asks the running editor to come to the front and exits.
/// Each test uses its own lock file, so it has its own pipe too.
/// </summary>
public sealed class SingleInstanceGuardTests : IDisposable
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "le-save-editor-tests", Guid.NewGuid().ToString("N"));
    private readonly List<SingleInstanceGuard> _guards = [];

    private string LockPath => Path.Combine(_folder, "instance.lock");

    public void Dispose()
    {
        foreach (var guard in _guards)
            guard.Dispose();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private SingleInstanceGuard Guard()
    {
        var guard = new SingleInstanceGuard(LockPath);
        _guards.Add(guard);
        return guard;
    }

    [Fact]
    public void TryAcquire_FirstInstance_BecomesPrimaryAndCreatesFolder()
    {
        var guard = Guard();

        Assert.True(guard.TryAcquire());
        Assert.True(guard.IsPrimary);
        Assert.True(File.Exists(LockPath));
    }

    [Fact]
    public void TryAcquire_WhileAnotherInstanceHoldsLock_Fails()
    {
        Assert.True(Guard().TryAcquire());

        var second = Guard();

        Assert.False(second.TryAcquire());
        Assert.False(second.IsPrimary);
    }

    [Fact]
    public void TryAcquire_Twice_StaysPrimary()
    {
        var guard = Guard();

        Assert.True(guard.TryAcquire());
        Assert.True(guard.TryAcquire());
    }

    [Fact]
    public void TryAcquire_AfterPrimaryDisposed_Succeeds()
    {
        var first = Guard();
        Assert.True(first.TryAcquire());

        first.Dispose();

        Assert.True(Guard().TryAcquire());
    }

    [Fact]
    public void SameLockFile_SamePipeName_OtherLockFile_OtherPipeName()
    {
        var other = new SingleInstanceGuard(Path.Combine(_folder, "other.lock"));
        _guards.Add(other);

        Assert.Equal(Guard().PipeName, Guard().PipeName);
        Assert.NotEqual(Guard().PipeName, other.PipeName);
    }

    [Fact]
    public void TrySignalPrimary_NobodyListening_ReturnsFalse() =>
        Assert.False(Guard().TrySignalPrimary(TimeSpan.FromMilliseconds(200)));

    [Fact]
    public async Task TryBecomePrimary_WhilePrimaryRuns_ActivatesItAndReturnsFalse()
    {
        var primary = Guard();
        Assert.True(primary.TryBecomePrimary(Wait));
        using var activated = new SemaphoreSlim(0);
        primary.StartListening(() => activated.Release());

        Assert.False(Guard().TryBecomePrimary(Wait));
        Assert.True(await activated.WaitAsync(Wait));
    }

    [Fact]
    public async Task StartListening_SeveralQuickStarts_ActivatesOncePerStart()
    {
        var primary = Guard();
        Assert.True(primary.TryAcquire());
        var count = 0;
        using var activated = new SemaphoreSlim(0);
        primary.StartListening(() =>
        {
            Interlocked.Increment(ref count);
            activated.Release();
        });

        var later = Guard();
        for (var i = 0; i < 5; i++)
            Assert.True(later.TrySignalPrimary(Wait));
        for (var i = 0; i < 5; i++)
            Assert.True(await activated.WaitAsync(Wait));

        Assert.Equal(5, Volatile.Read(ref count));
    }

    [Fact]
    public void TryBecomePrimary_PrimaryClosesWhileWaiting_TakesOver()
    {
        var closing = Guard();
        Assert.True(closing.TryAcquire());
        // Holds the lock without answering, like an editor that is shutting down after an update.
        _ = Task.Run(async () =>
        {
            await Task.Delay(500);
            closing.Dispose();
        });

        Assert.True(Guard().TryBecomePrimary(Wait));
    }

    [Fact]
    public void TryBecomePrimary_PrimaryNeverAnswers_GivesUpAfterWait()
    {
        Assert.True(Guard().TryAcquire());

        Assert.False(Guard().TryBecomePrimary(TimeSpan.Zero));
    }

    [Fact]
    public async Task StartListening_ActivationThrows_KeepsListening()
    {
        var primary = Guard();
        Assert.True(primary.TryAcquire());
        var calls = 0;
        using var activated = new SemaphoreSlim(0);
        primary.StartListening(() =>
        {
            activated.Release();
            if (Interlocked.Increment(ref calls) == 1)
                throw new InvalidOperationException("Activation failed.");
        });

        var later = Guard();
        Assert.True(later.TrySignalPrimary(Wait));
        Assert.True(await activated.WaitAsync(Wait));
        Assert.True(later.TrySignalPrimary(Wait));
        Assert.True(await activated.WaitAsync(Wait));
    }

    [Fact]
    public void StartListening_NotPrimary_Throws() =>
        Assert.Throws<InvalidOperationException>(() => Guard().StartListening(() => { }));

    [Fact]
    public void Dispose_StopsListening()
    {
        var primary = Guard();
        Assert.True(primary.TryAcquire());
        primary.StartListening(() => { });

        primary.Dispose();

        Assert.False(Guard().TrySignalPrimary(TimeSpan.FromMilliseconds(200)));
    }

    [Fact]
    public void Constructor_EmptyPath_Throws() =>
        Assert.Throws<ArgumentException>(() => new SingleInstanceGuard(" "));
}
