using System.Runtime.CompilerServices;

namespace MyWatchlist.Services;

/// <summary>
/// <c>await OffUiThread.Switch();</c> continues the rest of the method on a thread-pool thread.
/// SQLite in .NET runs synchronously even through the async API, so without this a query started from
/// the Android app's UI (Blazor runs on the main thread there) would block drawing until it finishes.
/// The caller still continues on its own thread (e.g. the UI) once the method completes.
/// </summary>
public static class OffUiThread
{
    public static Awaitable Switch() => default;

    public readonly struct Awaitable : ICriticalNotifyCompletion
    {
        public Awaitable GetAwaiter() => this;

        // Already on a pool thread without a UI / Blazor context: nothing to do.
        public bool IsCompleted => Thread.CurrentThread.IsThreadPoolThread && SynchronizationContext.Current is null;

        public void GetResult() { }

        public void OnCompleted(Action continuation) => ThreadPool.QueueUserWorkItem(c => c(), continuation, preferLocal: false);

        public void UnsafeOnCompleted(Action continuation) => ThreadPool.UnsafeQueueUserWorkItem(c => c(), continuation, preferLocal: false);
    }
}
