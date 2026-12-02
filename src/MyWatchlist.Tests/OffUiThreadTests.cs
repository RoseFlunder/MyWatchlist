namespace MyWatchlist.Tests;

/// <summary>Database work must leave the UI thread (in the app, Blazor runs on Android's main thread).</summary>
public sealed class OffUiThreadTests
{
    /// <summary>Stands in for the UI: a synchronization context the work would otherwise stay on.</summary>
    private sealed class FakeUiContext : SynchronizationContext;

    [Fact]
    public async Task Switch_moves_off_a_ui_context()
    {
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(new FakeUiContext());
        try
        {
            await OffUiThread.Switch();

            Assert.Null(SynchronizationContext.Current);
            Assert.True(Thread.CurrentThread.IsThreadPoolThread);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }

    [Fact]
    public async Task Catalog_query_works_when_called_from_a_ui_context()
    {
        using var db = new TestDb();
        db.Add("Dune");
        var catalog = TestCatalog.Service(db);

        var ui = new FakeUiContext();
        var before = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(ui);
        try
        {
            var result = await catalog.QueryAsync(new CatalogQuery(CatalogView.Popular));
            Assert.Equal("Dune", Assert.Single(result).Name);
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(before);
        }
    }
}
