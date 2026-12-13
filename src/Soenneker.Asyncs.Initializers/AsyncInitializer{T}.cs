using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Asyncs.Initializers.Abstract;
using Soenneker.Extensions.ValueTask;

namespace Soenneker.Asyncs.Initializers;

public sealed class AsyncInitializer<T> : IAsyncInitializer<T>
{
    private InitializationGate _gate;

    public AsyncInitializer(Action<T> init)
    {
        _gate = new InitializationGate(init ?? throw new ArgumentNullException(nameof(init)), 0);
    }

    public AsyncInitializer(Action<T, CancellationToken> init)
    {
        _gate = new InitializationGate(init ?? throw new ArgumentNullException(nameof(init)), 1);
    }

    public AsyncInitializer(Func<T, ValueTask> initAsync)
    {
        _gate = new InitializationGate(initAsync ?? throw new ArgumentNullException(nameof(initAsync)), 2);
    }

    public AsyncInitializer(Func<T, CancellationToken, ValueTask> initAsync)
    {
        _gate = new InitializationGate(initAsync ?? throw new ArgumentNullException(nameof(initAsync)), 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Init(T value, CancellationToken cancellationToken = default)
    {
        if (_gate.IsReady(nameof(AsyncInitializer<T>)))
            return ValueTask.CompletedTask;

        return InitSlowAsync(value, cancellationToken);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InitSync(T value, CancellationToken cancellationToken = default)
    {
        if (_gate.IsReady(nameof(AsyncInitializer<T>)))
            return;

        InitSlowSync(value, cancellationToken);
    }

    public bool IsInitialized => _gate.IsInitialized;

    public void Dispose() => _gate.DisposeAsync().AwaitSync();

    public ValueTask DisposeAsync() => _gate.DisposeAsync();

    private ValueTask InvokeInitializer(Delegate callback, T value, CancellationToken ct)
    {
        // Each constructor fixes the callback type. The tag occupies existing field
        // padding and avoids repeated delegate type tests during initialization.
        switch (_gate.Kind)
        {
            case 0:
                Unsafe.As<Action<T>>(callback)!(value);
                return default;
            case 1:
                Unsafe.As<Action<T, CancellationToken>>(callback)!(value, ct);
                return default;
            case 2:
                return Unsafe.As<Func<T, ValueTask>>(callback)!(value);
            default:
                return Unsafe.As<Func<T, CancellationToken, ValueTask>>(callback)!(value, ct);
        }
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask InitSlowAsync(T value, CancellationToken ct)
    {
        Delegate? callback;
        while (!_gate.TryEnter(nameof(AsyncInitializer<T>), ct, out callback, out Task? pending))
            await pending.WaitAsync(ct).ConfigureAwait(false);

        if (callback is null)
            return;

        try
        {
            await InvokeInitializer(callback, value, ct).NoSync();
            callback = null;
        }
        finally
        {
            _gate.Complete(callback);
        }
    }

    private void InitSlowSync(T value, CancellationToken ct)
    {
        Delegate? callback;
        while (!_gate.TryEnter(nameof(AsyncInitializer<T>), ct, out callback, out Task? pending))
            pending.Wait(ct);

        if (callback is null)
            return;

        try
        {
            InvokeInitializer(callback, value, ct).AwaitSyncSafe();
            callback = null;
        }
        finally
        {
            _gate.Complete(callback);
        }
    }
}
