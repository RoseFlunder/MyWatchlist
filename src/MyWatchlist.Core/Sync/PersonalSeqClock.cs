namespace MyWatchlist.Sync;

/// <summary>Strictly increasing change markers (based on UTC ticks) for <see cref="Data.Title.PersonalSeq"/>.</summary>
public static class PersonalSeqClock
{
    private static long _last;

    public static long Next()
    {
        while (true)
        {
            var last = Interlocked.Read(ref _last);
            var next = Math.Max(DateTime.UtcNow.Ticks, last + 1);
            if (Interlocked.CompareExchange(ref _last, next, last) == last) return next;
        }
    }
}
