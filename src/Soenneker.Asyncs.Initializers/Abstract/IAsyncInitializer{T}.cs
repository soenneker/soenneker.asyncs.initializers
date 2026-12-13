using System;
using System.Threading;
using System.Threading.Tasks;

namespace Soenneker.Asyncs.Initializers.Abstract;

/// <summary>
/// Initializes a value asynchronously and exposes it after initialization completes.
/// </summary>
public interface IAsyncInitializer<in T> : IDisposable, IAsyncDisposable
{
    /// <summary>
    /// Executes the initialization routine if it has not yet run; otherwise returns immediately.
    /// Concurrent callers wait for the current attempt. If it fails, another caller can retry.
    /// </summary>
    /// <param name="value">The value to pass to the initialization method.</param>
    /// <param name="cancellationToken">A token used to cancel waiting for initialization.</param>
    /// <returns>A value task to await once. To share the result, call <see cref="ValueTask.AsTask"/> once and share that task.</returns>
    ValueTask Init(T value, CancellationToken cancellationToken = default);

    /// <summary>
    /// Synchronously initializes the instance.
    /// </summary>
    /// <param name="value">Value used to initialize the instance.</param>
    /// <param name="cancellationToken">Token used to cancel the operation.</param>
    void InitSync(T value, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gets whether initialization has completed successfully.
    /// </summary>
    bool IsInitialized { get; }
}
