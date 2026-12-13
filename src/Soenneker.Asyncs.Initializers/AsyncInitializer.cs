using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Soenneker.Asyncs.Initializers.Abstract;
using Soenneker.Extensions.ValueTask;

namespace Soenneker.Asyncs.Initializers;

public sealed class AsyncInitializer : IAsyncInitializer
{
    private InitializationGate _gate;

    public AsyncInitializer(Action init)
    {
        _gate = new InitializationGate(init ?? throw new ArgumentNullException(nameof(init)), 0);
    }

    public AsyncInitializer(Action<CancellationToken> init)
    {
        _gate = new InitializationGate(init ?? throw new ArgumentNullException(nameof(init)), 1);
    }

    public AsyncInitializer(Func<ValueTask> initAsync)
    {
        _gate = new InitializationGate(initAsync ?? throw new ArgumentNullException(nameof(initAsync)), 2);
    }

    public AsyncInitializer(Func<CancellationToken, ValueTask> initAsync)
    {
        _gate = new InitializationGate(initAsync ?? throw new ArgumentNullException(nameof(initAsync)), 3);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ValueTask Init(CancellationToken cancellationToken = default)
    {
        if (_gate.IsReady(nameof(AsyncInitializer)))
            return ValueTask.CompletedTask;

        return InitSlowAsync(cancellationToken);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public void InitSync(CancellationToken cancellationToken = default)
    {
        if (_gate.IsReady(nameof(AsyncInitializer)))
            return;

        InitSlowSync(cancellationToken);
    }

    public bool IsInitialized => _gate.IsInitialized;

    public void Dispose() => _gate.DisposeAsync().AwaitSync();

    public ValueTask DisposeAsync() => _gate.DisposeAsync();

    private ValueTask InvokeInitializer(Delegate callback, CancellationToken ct)
    {
        // Each constructor fixes the callback type. The tag occupies existing field
        // padding and avoids repeated delegate type tests during initialization.
        switch (_gate.Kind)
        {
            case 0:
                Unsafe.As<Action>(callback)!();
                return default;
            case 1:
                Unsafe.As<Action<CancellationToken>>(callback)!(ct);
                return default;
            case 2:
                return Unsafe.As<Func<ValueTask>>(callback)!();
            default:
                return Unsafe.As<Func<CancellationToken, ValueTask>>(callback)!(ct);
        }
    }

    [AsyncMethodBuilder(typeof(PoolingAsyncValueTaskMethodBuilder))]
    private async ValueTask InitSlowAsync(CancellationToken ct)
    {
        Delegate? callback;
        while (!_gate.TryEnter(nameof(AsyncInitializer), ct, out callback, out Task? pending))
            await pending.WaitAsync(ct).ConfigureAwait(false);

        if (callback is null)
            return;

        try
        {
            await InvokeInitializer(callback, ct).NoSync();
            callback = null;
        }
        finally
        {
            _gate.Complete(callback);
        }
    }

    private void InitSlowSync(CancellationToken ct)
    {
        Delegate? callback;
        while (!_gate.TryEnter(nameof(AsyncInitializer), ct, out callback, out Task? pending))
            pending.Wait(ct);

        if (callback is null)
            return;

        try
        {
            InvokeInitializer(callback, ct).AwaitSyncSafe();
            callback = null;
        }
        finally
        {
            _gate.Complete(callback);
        }
    }
}
