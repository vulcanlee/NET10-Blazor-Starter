using Microsoft.Data.Sqlite;
using MyProject.Business.Helpers;
using MyProject.Business.Startup;

namespace MyProject.Tests;

/// <summary>升級前快照（0.10.52）的檔案本身：內容一致、通過檢查、放在資料庫旁、只留最新幾份。</summary>
public sealed class PreMigrationBackupTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "MyProjectPreMigrationFile", Guid.NewGuid().ToString("N"));

    public PreMigrationBackupTests()
    {
        Directory.CreateDirectory(directory);
    }

    [Fact]
    public async Task Create_ShouldCopyTheDatabaseNextToIt_WithTheMigrationAndTimeInTheName()
    {
        var database = await CreateDatabaseAsync("BackendDB.db", rows: 3);
        var now = new DateTime(2026, 12, 9, 8, 30, 15);

        var first = await PreMigrationBackup.CreateAsync(database, "20261201_Old", now, CancellationToken.None);
        var second = await PreMigrationBackup.CreateAsync(database, "20261201_Old", now, CancellationToken.None);

        Assert.Equal(Path.Combine(directory, PreMigrationBackup.DirectoryName, "BackendDB-20261201_Old-20261209-083015.db"), first);
        Assert.NotEqual(first, second);
        Assert.True(SqliteSnapshot.IsOk(await SqliteSnapshot.QuickCheckAsync(first)));
        await using var connection = SqliteSnapshot.OpenRawConnection(first, SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM Sample";
        Assert.Equal(3L, await command.ExecuteScalarAsync());
    }

    [Fact]
    public void Prune_ShouldKeepTheNewestThree()
    {
        var folder = Path.Combine(directory, PreMigrationBackup.DirectoryName);
        Directory.CreateDirectory(folder);
        var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 5; i++)
        {
            var file = Path.Combine(folder, $"BackendDB-m-{i}.db");
            File.WriteAllText(file, "x");
            File.SetCreationTimeUtc(file, start.AddDays(i));
        }

        var deleted = PreMigrationBackup.Prune(folder);

        Assert.Equal(["BackendDB-m-0.db", "BackendDB-m-1.db"], deleted.Order());
        Assert.Equal(3, Directory.GetFiles(folder).Length);
        Assert.Empty(PreMigrationBackup.Prune(Path.Combine(directory, "missing")));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // 暫存目錄清不掉不影響測試結果。
        }
    }

    private async Task<string> CreateDatabaseAsync(string name, int rows)
    {
        var file = Path.Combine(directory, name);
        await using var connection = SqliteSnapshot.OpenRawConnection(file, SqliteOpenMode.ReadWriteCreate);
        await using var command = connection.CreateCommand();
        command.CommandText = "CREATE TABLE Sample (Id INTEGER PRIMARY KEY);"
            + string.Concat(Enumerable.Range(1, rows).Select(i => $"INSERT INTO Sample (Id) VALUES ({i});"));
        await command.ExecuteNonQueryAsync();
        return file;
    }
}
