namespace ChinaChessAssistant;

internal sealed class SingleInstanceGuard : IDisposable
{
    internal const string MutexName = @"Local\ChinaChessAssistant";

    private readonly Mutex mutex;

    internal SingleInstanceGuard(string name)
    {
        mutex = new Mutex(initiallyOwned: true, name, out var createdNew);
        IsFirstInstance = createdNew;
    }

    internal bool IsFirstInstance { get; }

    public void Dispose()
    {
        if (IsFirstInstance)
            mutex.ReleaseMutex();
        mutex.Dispose();
    }
}
