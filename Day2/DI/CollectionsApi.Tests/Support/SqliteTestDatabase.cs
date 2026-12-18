namespace CollectionsApi.Tests.Support;

/// <summary>A temporary SQLite file, so tests run against a real relational database.</summary>
public sealed class SqliteTestDatabase : IDisposable
{
    private readonly string _path =
        Path.Combine(Path.GetTempPath(), $"collections-test-{Guid.NewGuid():N}.db");

    // Without pooling the file is released, and can be deleted, as soon as connections close.
    public string ConnectionString => $"Data Source={_path};Pooling=False";

    public void Dispose() => File.Delete(_path);
}
