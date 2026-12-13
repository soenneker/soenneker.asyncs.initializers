using System;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Asyncs.Initializers.Abstract;

/// <summary>
/// A one-time initialization gate with an allocation-free fast path after success. Ensures a given asynchronous initialization routine runs exactly once, even under concurrent callers, with support for cancellation, safe publication, and disposal.
/// </summary>
public interface IAsyncInitializer : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Executes the initialization routine if it has not yet run; otherwise returns immediately.
    /// Concurrent callers wait for the current attempt. If it fails, another caller can retry.
    /// </summary>
    /// <param name="cancellationToken">A token used to cancel waiting for initialization.</param>
    /// <returns>A value task to await once. To share the result, call <see cref="ValueTask.AsTask"/> once and share that task.</returns>
    ValueTask Init(CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronously initializes the instance.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    void InitSync(CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets whether initialization has completed successfully.
    /// </summary>
    bool IsInitialized { get; }
}
