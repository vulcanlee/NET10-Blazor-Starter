using System.Globalization;
using MyProject.Business.Helpers;

namespace MyProject.Business.Startup;

/// <summary>
/// 升級前快照（0.10.52 起）：啟動時有待執行的 migration，就先把資料庫以 <c>VACUUM INTO</c> 複製到資料庫旁的
/// <c>pre-migration/</c>，通過 <c>quick_check</c> 才套用 migration。升級或資料轉換出錯時，可停站後用這份檔案換回原本的資料庫。
///
/// 刻意放在資料庫旁而不是 <c>BackupPath</c>：資料暴露程度與正式資料庫相同（備份目錄的檔案會被複製、下載），
/// 而且備份清單與輪替只認 <c>backup-*.zip</c>。只保留最新 <see cref="KeepCount"/> 份。
/// </summary>
public static class PreMigrationBackup
{
    public const string DirectoryName = "pre-migration";
    public const int KeepCount = 3;
    private const string StampFormat = "yyyyMMdd-HHmmss";

    /// <summary>建立快照並檢查；回傳快照的完整路徑。檢查不通過時刪掉快照並丟出 <see cref="InvalidDataException"/>。</summary>
    public static async Task<string> CreateAsync(string databaseFile, string lastAppliedMigration, DateTime localNow, CancellationToken cancellationToken)
    {
        var directory = DirectoryOf(databaseFile);
        Directory.CreateDirectory(directory);

        var baseName = $"{Path.GetFileNameWithoutExtension(databaseFile)}-{lastAppliedMigration}-{localNow.ToString(StampFormat, CultureInfo.InvariantCulture)}";
        var target = Path.Combine(directory, baseName + ".db");
        for (var n = 2; File.Exists(target); n++)
        {
            target = Path.Combine(directory, $"{baseName}-{n}.db");
        }

        await SqliteSnapshot.CreateAsync(databaseFile, target, cancellationToken);
        var check = await SqliteSnapshot.QuickCheckAsync(target, cancellationToken);
        if (!SqliteSnapshot.IsOk(check))
        {
            File.Delete(target);
            throw new InvalidDataException("升級前快照沒有通過 quick_check，資料庫可能已損毀。");
        }

        return target;
    }

    public static string DirectoryOf(string databaseFile)
        => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(databaseFile))!, DirectoryName);

    /// <summary>依建立時間只留最新的 <paramref name="keep"/> 份；回傳刪掉的檔名。刪不掉時丟出例外，由呼叫端記錄（下一次升級再試）。</summary>
    public static IReadOnlyList<string> Prune(string directory, int keep = KeepCount)
    {
        if (!Directory.Exists(directory))
        {
            return [];
        }

        var deleted = new List<string>();
        foreach (var file in new DirectoryInfo(directory).GetFiles("*.db")
                     .OrderByDescending(x => x.CreationTimeUtc)
                     .ThenByDescending(x => x.Name, StringComparer.Ordinal)
                     .Skip(keep))
        {
            file.Delete();
            deleted.Add(file.Name);
        }

        return deleted;
    }
}
