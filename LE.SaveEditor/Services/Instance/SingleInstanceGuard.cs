using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace LE.SaveEditor.Services.Instance;

/// <summary>
/// Keeps one editor running per user. The first instance holds an exclusive lock on a file and listens on a named pipe;
/// a later instance finds the file locked, asks the running one (through the pipe) to come to the front, and exits.
/// </summary>
/// <remarks>
/// The lock is released by the operating system when the process ends (even when it crashes), so a stale lock file
/// never blocks the next start. The pipe only accepts connections of the same user and costs nothing while idle.
/// </remarks>
public sealed class SingleInstanceGuard : IDisposable
{
    /// <summary>What a later instance sends to the running one.</summary>
    private static readonly byte[] ActivateMessage = "activate"u8.ToArray();

    /// <summary>How long a later instance waits for the running one to answer before trying again.</summary>
    private static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(1);

    /// <summary>Pause between two tries while the running instance is starting or closing.</summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromMilliseconds(200);

    private readonly string _lockPath;
    private readonly CancellationTokenSource _stopListening = new();
    private FileStream? _lock;
    private Task? _listener;
    private bool _isDisposed;

    /// <param name="lockPath">
    /// Lock file; its folder is created when missing. Every instance using the same path (and user) is the same app.
    /// </param>
    public SingleInstanceGuard(string lockPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lockPath);
        _lockPath = Path.GetFullPath(lockPath);
        PipeName = CreatePipeName(_lockPath);
    }

    /// <summary>The lock file of the editor in the user's application data folder.</summary>
    public static string DefaultLockPath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LE.SaveEditor", "instance.lock");

    /// <summary>Name of the pipe the running instance listens on (derived from the lock file).</summary>
    public string PipeName { get; }

    /// <summary>This process holds the lock: it is the running instance.</summary>
    public bool IsPrimary => _lock is not null;

    /// <summary>
    /// Makes this process the running instance, or hands over to the one already running.
    /// </summary>
    /// <param name="waitForPrimary">
    /// How long to keep trying while the running instance neither answers nor releases the lock (it is starting or
    /// closing, e.g. right after an update).
    /// </param>
    /// <returns>
    /// <c>true</c> when this process is the running instance and should start; <c>false</c> when another instance was
    /// asked to come to the front (or did not answer in time) and this process should exit.
    /// </returns>
    public bool TryBecomePrimary(TimeSpan waitForPrimary)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            if (TryAcquire())
                return true;

            if (TrySignalPrimary(ConnectTimeout))
                return false;

            if (deadline.Elapsed >= waitForPrimary)
                return false;

            Thread.Sleep(RetryDelay);
        }
    }

    /// <summary>Takes the lock when no other instance holds it.</summary>
    public bool TryAcquire()
    {
        if (_lock is not null)
            return true;

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_lockPath)!);
            // FileShare.None is an exclusive lock: a share lock on Windows, flock on Linux and macOS.
            _lock = new FileStream(_lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Asks the running instance to come to the front; <c>false</c> when it did not answer.</summary>
    public bool TrySignalPrimary(TimeSpan timeout)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect((int)Math.Clamp(timeout.TotalMilliseconds, 0, int.MaxValue));
            client.Write(ActivateMessage);
            client.Flush();
            return true;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Starts listening for later instances; <paramref name="onActivationRequested"/> runs (on a pool thread) each time
    /// one asks this instance to come to the front. Only the running instance listens; calling it again does nothing.
    /// </summary>
    public void StartListening(Action onActivationRequested)
    {
        ArgumentNullException.ThrowIfNull(onActivationRequested);
        if (!IsPrimary)
            throw new InvalidOperationException("Only the running instance can listen for other instances.");
        if (_listener is not null)
            return;

        _listener = Task.Run(() => ListenAsync(onActivationRequested, _stopListening.Token));
    }

    public void Dispose()
    {
        if (_isDisposed)
            return;
        _isDisposed = true;

        _stopListening.Cancel();
        try
        {
            // The listener ends as soon as its pending wait is cancelled.
            _listener?.Wait(TimeSpan.FromSeconds(1));
        }
        catch (AggregateException)
        {
            // Already logged by the listener; nothing else to release.
        }

        _stopListening.Dispose();
        _lock?.Dispose();
        _lock = null;
    }

    private async Task ListenAsync(Action onActivationRequested, CancellationToken cancellationToken)
    {
        var buffer = new byte[ActivateMessage.Length];
        NamedPipeServerStream? server = null;
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    server ??= CreateServer();
                    await server.WaitForConnectionAsync(cancellationToken).ConfigureAwait(false);

                    // The next server is open before this one closes: an instance started meanwhile is not turned away.
                    var connected = server;
                    server = null;
                    await using (connected.ConfigureAwait(false))
                    {
                        server = CreateServer();
                        var read = await connected
                            .ReadAtLeastAsync(buffer, buffer.Length, throwOnEndOfStream: false, cancellationToken)
                            .ConfigureAwait(false);
                        if (buffer.AsSpan(0, read).SequenceEqual(ActivateMessage))
                            onActivationRequested();
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    return;
                }
                catch (Exception ex)
                {
                    // A client that went away mid-message, the pipe could not be created or the activation failed: it
                    // must never take the editor down. Wait a moment so a lasting failure does not spin, then go on.
                    Debug.WriteLine($"Single instance listener: {ex}");
                    try
                    {
                        await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            if (server is not null)
                await server.DisposeAsync().ConfigureAwait(false);
        }
    }

    private NamedPipeServerStream CreateServer() => new(
        PipeName, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);

    /// <summary>
    /// A short name unique to the lock file (and so to the user): on Linux and macOS the pipe is a socket file whose path
    /// must stay short.
    /// </summary>
    private static string CreatePipeName(string lockPath)
    {
        var path = OperatingSystem.IsWindows() ? lockPath.ToUpperInvariant() : lockPath;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(path));
        return $"LE.SaveEditor.{Convert.ToHexString(hash, 0, 8)}";
    }
}
