using Microsoft.Data.Sqlite;

namespace MyProject.Business.Helpers;

/// <summary>
/// SQLite 資料庫的線上快照與快速檢查（0.10.52 起由系統備份與「升級前快照」共用）。
///
/// 一律用不經連線池的原生連線（快照檔不能被池子裡的連線鎖著）、不設逾時（大資料庫超過預設 30 秒），
/// 也不經 EF（避免慢查詢攔截器與預設逾時）。
/// </summary>
public static class SqliteSnapshot
{
    public static SqliteConnection OpenRawConnection(string file, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = file,
            Mode = mode,
            Pooling = false,
        }.ToString());
        connection.Open();
        return connection;
    }

    /// <summary>以 <c>VACUUM INTO</c> 把運作中的資料庫複製成一致的單一檔案；目的檔不可以已存在。</summary>
    public static async Task CreateAsync(string databaseFile, string target, CancellationToken cancellationToken)
    {
        await using var connection = OpenRawConnection(databaseFile, SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "VACUUM INTO $target";
        command.Parameters.AddWithValue("$target", target);
        command.CommandTimeout = 0;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary><c>PRAGMA quick_check</c>：正常時回 "ok"，否則回第一筆問題描述。</summary>
    public static async Task<string> QuickCheckAsync(string databaseFile, CancellationToken cancellationToken = default)
    {
        await using var connection = OpenRawConnection(databaseFile, SqliteOpenMode.ReadOnly);
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA quick_check";
        command.CommandTimeout = 0;
        return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken)) ?? string.Empty;
    }

    public static bool IsOk(string? quickCheckResult)
        => string.Equals(quickCheckResult, "ok", StringComparison.OrdinalIgnoreCase);
}
