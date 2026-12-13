using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Asyncs.Initializers.Tests;

public sealed class InitializerRegressionTests
{
    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async ValueTask Every_callback_shape_runs_once(int shape, CancellationToken cancellationToken)
    {
        int calls = 0;
        using var cancellation = new CancellationTokenSource();
        CancellationToken observed = default;
        using AsyncInitializer initializer = shape switch
        {
            0 => new((Action)(() => calls++)),
            1 => new((Action<CancellationToken>)(ct => { observed = ct; calls++; })),
            2 => new((Func<ValueTask>)(async () => { await Task.Yield(); calls++; })),
            _ => new((Func<CancellationToken, ValueTask>)(async ct => { await Task.Yield(); observed = ct; calls++; }))
        };

        await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => Task.Run(async () => await initializer.Init(cancellation.Token), cancellationToken: cancellationToken)));
        initializer.InitSync(cancellation.Token);
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(initializer.IsInitialized).IsTrue();
        if (shape is 1 or 3)
            await Assert.That(observed).IsEqualTo(cancellation.Token);
    }

    [Test]
    [Arguments(0)]
    [Arguments(1)]
    [Arguments(2)]
    [Arguments(3)]
    public async ValueTask Generic_callback_shapes_preserve_state_and_token(int shape, CancellationToken cancellationToken)
    {
        int calls = 0, observedValue = 0;
        CancellationToken observedToken = default;
        using var cancellation = new CancellationTokenSource();
        await using AsyncInitializer<int> initializer = shape switch
        {
            0 => new((Action<int>)(value => { observedValue = value; calls++; })),
            1 => new((Action<int, CancellationToken>)((value, ct) => { observedValue = value; observedToken = ct; calls++; })),
            2 => new((Func<int, ValueTask>)(async value => { await Task.Yield(); observedValue = value; calls++; })),
            _ => new((Func<int, CancellationToken, ValueTask>)(async (value, ct) => { await Task.Yield(); observedValue = value; observedToken = ct; calls++; }))
        };

        initializer.InitSync(42, cancellation.Token);
        await initializer.Init(99, cancellation.Token);
        await Assert.That(calls).IsEqualTo(1);
        await Assert.That(observedValue).IsEqualTo(42);
        if (shape is 1 or 3)
            await Assert.That(observedToken).IsEqualTo(cancellation.Token);
    }

    [Test]
    public async ValueTask Failure_can_retry_and_disposal_rejects_further_initialization(CancellationToken cancellationToken)
    {
        int calls = 0;
        var initializer = new AsyncInitializer((Action)(() =>
        {
            if (++calls == 1)
                throw new InvalidOperationException();
        }));
        await Assert.That(async () => await initializer.Init(cancellationToken: cancellationToken)).Throws<InvalidOperationException>();
        await initializer.Init(cancellationToken: cancellationToken);
        await initializer.DisposeAsync();
        await Assert.That(() => initializer.InitSync(cancellationToken: cancellationToken)).Throws<ObjectDisposedException>();
        await Assert.That(calls).IsEqualTo(2);
    }

    [Test]
    public async ValueTask Canceled_waiter_does_not_cancel_the_owner_or_other_waiters(CancellationToken cancellationToken)
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int calls = 0;
        using var initializer = new AsyncInitializer((Func<ValueTask>)(() =>
        {
            calls++;
            return new ValueTask(finish.Task);
        }));
        using var source = new CancellationTokenSource();
        ValueTask owner = initializer.Init(cancellationToken);
        Task canceled = initializer.Init(source.Token).AsTask();
        ValueTask other = initializer.Init(cancellationToken);
        source.Cancel();
        try
        {
            await Assert.That(async () => await canceled.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken))
                        .Throws<OperationCanceledException>();
        }
        finally
        {
            finish.SetResult();
        }

        await owner;
        await other;
        await Assert.That(calls).IsEqualTo(1);
    }

    [Test]
    public async ValueTask Waiting_caller_retries_with_its_own_value(CancellationToken cancellationToken)
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        int observed = 0;
        using var initializer = new AsyncInitializer<int>((Func<int, ValueTask>)(value =>
        {
            observed = value;
            return value == 1 ? new ValueTask(finish.Task) : default;
        }));
        Task owner = initializer.Init(1, cancellationToken).AsTask();
        Task retry = initializer.Init(2, cancellationToken).AsTask();
        finish.SetException(new InvalidOperationException());
        await Assert.That(async () => await owner).Throws<InvalidOperationException>();
        await retry.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await Assert.That(observed).IsEqualTo(2);
        await Assert.That(initializer.IsInitialized).IsTrue();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async ValueTask Disposal_waits_for_active_attempt_and_closes_gate(bool fail, CancellationToken cancellationToken)
    {
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var initializer = new AsyncInitializer((Func<ValueTask>)(() => new ValueTask(finish.Task)));
        Task owner = initializer.Init(cancellationToken).AsTask();
        Task waiting = initializer.Init(cancellationToken).AsTask();
        Task disposal = initializer.DisposeAsync().AsTask();
        bool completedEarly = disposal.IsCompleted;
        if (fail)
            finish.SetException(new InvalidOperationException());
        else
            finish.SetResult();

        await disposal.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        if (fail)
            await Assert.That(async () => await owner).Throws<InvalidOperationException>();
        else
            await owner;

        await Assert.That(completedEarly).IsFalse();
        await Assert.That(async () => await waiting).Throws<ObjectDisposedException>();
        await Assert.That(() => initializer.InitSync(cancellationToken)).Throws<ObjectDisposedException>();
        await Assert.That(initializer.IsInitialized).IsFalse();
    }

    [Test]
    public async ValueTask Sync_initialization_can_wait_for_a_pooled_callback(CancellationToken cancellationToken)
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var inner = new AsyncInitializer((Func<ValueTask>)(() => new ValueTask(finish.Task)));
        using var outer = new AsyncInitializer((Func<ValueTask>)(() =>
        {
            ValueTask operation = inner.Init(cancellationToken);
            started.SetResult();
            return operation;
        }));

        Task caller = Task.Run(() => outer.InitSync(cancellationToken), cancellationToken);
        try
        {
            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        }
        finally
        {
            finish.SetResult();
        }

        await caller.WaitAsync(TimeSpan.FromSeconds(5), cancellationToken);
        await Assert.That(inner.IsInitialized && outer.IsInitialized).IsTrue();
    }
}
