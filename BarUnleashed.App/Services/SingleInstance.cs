// SPDX-License-Identifier: GPL-3.0-or-later
using System.IO.Pipes;

namespace BarUnleashed.App.Services;

/// <summary>One running copy per user. A second launch asks the first to show its window, then exits.</summary>
public sealed class SingleInstance : IDisposable
{
    private const string Name = "BarUnleashed.SingleInstance";
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    public event EventHandler? ShowRequested;

    public static SingleInstance? TryAcquire()
    {
        var mutex = new Mutex(initiallyOwned: true, PipeName(), out var created);
        if (created) return new SingleInstance(mutex);
        mutex.Dispose();
        SignalExisting();
        return null;
    }

    private static string PipeName() => $"{Name}.{Environment.UserName}";

    private static void SignalExisting()
    {
        try
        {
            using var client = new NamedPipeClientStream(".", PipeName(), PipeDirection.Out);
            client.Connect(1500);
            client.WriteByte(1);
        }
        catch (Exception) { /* the first instance is starting or gone */ }
    }

    public void Listen()
    {
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName(), PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                    await server.WaitForConnectionAsync(_cts.Token);
                    var b = new byte[1];
                    _ = await server.ReadAsync(b, _cts.Token);
                    ShowRequested?.Invoke(this, EventArgs.Empty);
                }
                catch (OperationCanceledException) { return; }
                catch (Exception) { await Task.Delay(500); }
            }
        });
    }

    public void Dispose()
    {
        _cts.Cancel();
        try { _mutex.ReleaseMutex(); } catch (Exception) { }
        _mutex.Dispose();
    }
}
