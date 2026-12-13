using Soenneker.Atomics.ValueBools;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Asyncs.Initializers;

// Stored inline. Only overlapping calls need a shared completion signal.
internal struct InitializationGate(Delegate initializer, byte kind)
{
    private static readonly object _running = new();

    // Delegate = available, running marker or completion source = owned, null = success.
    private object? _state = initializer;
    private ValueAtomicBool _disposed;

    internal readonly byte Kind = kind;

    private bool IsDisposed => _disposed.Read();

    internal bool IsInitialized => Volatile.Read(in _state) is null && !IsDisposed;

    internal bool IsReady(string name)
    {
        object? state = Volatile.Read(in _state);
        if (IsDisposed)
            throw new ObjectDisposedException(name);

        return state is null;
    }

    internal bool TryEnter(string name, CancellationToken ct, out Delegate? callback, [NotNullWhen(false)] out Task? pending)
    {
        while (true)
        {
            object? state = Volatile.Read(ref _state);
            // Read disposal after the snapshot so a stale caller cannot claim
            // a callback after disposal has cleared it.
            if (IsDisposed)
                throw new ObjectDisposedException(name);

            ct.ThrowIfCancellationRequested();
            callback = state as Delegate;
            pending = null;
            if (state is null)
                return true;

            if (callback is not null)
            {
                if (ReferenceEquals(Interlocked.CompareExchange(ref _state, _running, state), state))
                    return true;

                continue;
            }

            pending = GetPending(state);
            if (pending is not null)
                return false;
        }
    }

    private Task? GetPending(object state)
    {
        if (state is TaskCompletionSource existing)
            return existing.Task;

        var signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        return ReferenceEquals(Interlocked.CompareExchange(ref _state, signal, _running), _running) ? signal.Task : null;
    }

    internal void Complete(Delegate? retry)
    {
        // Publish success or restore the callback before waking contenders.
        object? previous = Interlocked.Exchange(ref _state, retry);
        // A disposer that joined this attempt leaves cleanup to the owner.
        if (retry is not null && IsDisposed)
            Interlocked.CompareExchange(ref _state, null, retry);

        if (previous is TaskCompletionSource signal)
            signal.SetResult();
    }

    internal ValueTask DisposeAsync()
    {
        if (!_disposed.TrySetTrue())
            return default;

        while (true)
        {
            object? state = Volatile.Read(ref _state);
            if (state is null)
                return default;

            if (state is Delegate)
            {
                if (ReferenceEquals(Interlocked.CompareExchange(ref _state, null, state), state))
                    return default;

                continue;
            }

            Task? pending = GetPending(state);
            if (pending is not null)
                return new ValueTask(pending);
        }
    }
}
