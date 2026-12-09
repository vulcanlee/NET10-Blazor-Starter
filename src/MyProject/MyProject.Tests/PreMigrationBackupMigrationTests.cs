using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyProject.AccessDatas;
using MyProject.Business.Helpers;
using MyProject.Business.Startup;
using MyProject.Share.Helpers;

namespace MyProject.Tests;

/// <summary>
/// 升級前快照（0.10.52）：既有資料庫有待執行的 migration 時，<see cref="DatabaseInitializer"/> 先快照再升級。
///
/// 用 <c>IMigrator</c> 退回前一版 migration 模擬「舊版資料庫」，依賴腳手架自己的 migration 歷史，所以獨立成一個檔案：
/// <c>scripts/New-StarterProject.ps1</c> 衍生時會刪掉本檔（見 <c>ScaffoldScriptConventionTests</c>）。
/// 不需要 migration 歷史的部分（快照內容、輪替）在 <see cref="PreMigrationBackupTests"/>。
/// </summary>
public sealed class PreMigrationBackupMigrationTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "MyProjectPreMigration", Guid.NewGuid().ToString("N"));
    private readonly string databaseFile;
    private readonly string connectionString;

    public PreMigrationBackupMigrationTests()
    {
        Directory.CreateDirectory(directory);
        databaseFile = Path.Combine(directory, MagicObjectHelper.SQLiteDatabaseFilename);
        connectionString = new SqliteConnectionStringBuilder { DataSource = databaseFile, Pooling = false }.ToString();
    }

    [Fact]
    public async Task PendingMigration_ShouldSnapshotTheOldDatabaseBeforeUpgrading_OnlyOnce()
    {
        string previous;
        await using (var context = CreateContext())
        {
            previous = context.Database.GetMigrations().SkipLast(1).Last();
            await context.Database.GetService<IMigrator>().MigrateAsync(previous);
        }

        await InitializeAsync();
        await InitializeAsync();

        var snapshot = Assert.Single(Directory.GetFiles(Path.Combine(directory, PreMigrationBackup.DirectoryName)));
        Assert.Contains(previous, Path.GetFileName(snapshot), StringComparison.Ordinal);
        Assert.True(SqliteSnapshot.IsOk(await SqliteSnapshot.QuickCheckAsync(snapshot)));
        await using (var connection = SqliteSnapshot.OpenRawConnection(snapshot, SqliteOpenMode.ReadOnly))
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT MAX(MigrationId) FROM __EFMigrationsHistory";
            Assert.Equal(previous, await command.ExecuteScalarAsync());
        }

        await using (var context = CreateContext())
        {
            Assert.Empty(await context.Database.GetPendingMigrationsAsync());
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(directory, recursive: true);
        }
        catch (IOException)
        {
            // 暫存目錄清不掉不影響測試結果。
        }
    }

    private BackendDBContext CreateContext()
        => new(new DbContextOptionsBuilder<BackendDBContext>().UseSqlite(connectionString).Options);

    private async Task InitializeAsync()
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => CreateContext());
        await using var provider = services.BuildServiceProvider();
        var initializer = new DatabaseInitializer(
            provider.GetRequiredService<IServiceScopeFactory>(),
            Options.Create(new DatabaseInitializerOptions()),
            NullLogger<DatabaseInitializer>.Instance);
        await initializer.InitializeAsync(CancellationToken.None);
    }
}
