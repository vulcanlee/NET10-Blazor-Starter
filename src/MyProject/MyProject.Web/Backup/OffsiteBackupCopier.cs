using Microsoft.Extensions.Options;
using MyProject.Web.Configuration;

namespace MyProject.Web.Backup;

/// <summary>異地複製的現況（系統巡檢用）：Off＝沒設定；Copied＝最新一份已在異地且大小相同；Missing＝沒有、大小不同或讀不到異地位置。</summary>
public static class OffsiteCopyStates
{
    public const string Off = "Off";

    public const string Copied = "Copied";

    public const string Missing = "Missing";
}

/// <summary>
/// 備份的異地複製（0.10.52 起，<see cref="BackupSettings.OffsiteCopyPath"/>）：備份成功後由 <c>SystemBackupJob</c> 呼叫。
///
/// 先寫成 <c>*.partial</c>、比對 SHA-256 相同才改成正式檔名，所以異地位置不會出現寫到一半的檔案；
/// 異地只認和本機相同格式的檔名（<c>backup-yyyyMMdd-HHmmss[-n].zip</c>），輪替時不會動到別人放的檔案。
/// 錯誤訊息只有固定用語（會出現在排程紀錄與通知），路徑只寫進日誌。
/// </summary>
public sealed class OffsiteBackupCopier
{
    private readonly BackupStore store;
    private readonly IOptionsMonitor<BackupSettings> options;
    private readonly ILogger<OffsiteBackupCopier> logger;

    public OffsiteBackupCopier(BackupStore store, IOptionsMonitor<BackupSettings> options, ILogger<OffsiteBackupCopier> logger)
    {
        this.store = store;
        this.options = options;
        this.logger = logger;
    }

    /// <summary>異地位置；沒設定時回 null。</summary>
    public string? Target => string.IsNullOrWhiteSpace(options.CurrentValue.OffsiteCopyPath) ? null : options.CurrentValue.OffsiteCopyPath.Trim();

    /// <summary>複製一份備份到異地；成功回 null，失敗回原因（固定用語）。</summary>
    public async Task<string?> CopyAsync(string fileName, CancellationToken cancellationToken)
    {
        var target = Target;
        var source = store.TryResolveFullPath(fileName);
        if (target is null || source is null || !File.Exists(source))
        {
            return "找不到要複製的備份檔。";
        }

        var destination = Path.Combine(target, fileName);
        var partial = destination + BackupStore.PartialExtension;
        try
        {
            Directory.CreateDirectory(target);
            await using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
            await using (var output = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                await input.CopyToAsync(output, cancellationToken);
            }

            if (!string.Equals(await BackupStore.Sha256Async(source, cancellationToken), await BackupStore.Sha256Async(partial, cancellationToken), StringComparison.Ordinal))
            {
                File.Delete(partial);
                logger.LogWarning("Offsite backup copy did not match the original. FileName={FileName}", fileName);
                return "複製到異地的檔案與原檔的雜湊不同。";
            }

            File.Move(partial, destination, overwrite: true);
            logger.LogInformation("Backup copied offsite. FileName={FileName}", fileName);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(partial);
            logger.LogWarning(ex, "Offsite backup copy failed. FileName={FileName}, Target={Target}", fileName, target);
            return "無法寫入異地位置（網路位置離線、沒有權限或空間不足）。";
        }
    }

    /// <summary>異地只留最新 <paramref name="keepCount"/> 份（0＝不刪），回傳刪掉的檔名；刪不掉的留到下一次。</summary>
    public IReadOnlyList<string> Prune(int keepCount)
    {
        var target = Target;
        if (keepCount <= 0 || target is null || !Directory.Exists(target))
        {
            return [];
        }

        var deleted = new List<string>();
        foreach (var name in BackupFileNames(target).Skip(keepCount))
        {
            try
            {
                File.Delete(Path.Combine(target, name));
                deleted.Add(name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Old offsite backup could not be deleted. FileName={FileName}", name);
            }
        }

        return deleted;
    }

    /// <summary>巡檢用：最新一份本機備份是否已在異地、而且大小相同（見 <see cref="OffsiteCopyStates"/>）。</summary>
    public string Inspect(BackupFileInfo? latest)
    {
        var target = Target;
        if (target is null)
        {
            return OffsiteCopyStates.Off;
        }

        if (latest is null)
        {
            return OffsiteCopyStates.Copied;
        }

        try
        {
            var copy = new FileInfo(Path.Combine(target, latest.FileName));
            return copy.Exists && copy.Length == latest.SizeBytes ? OffsiteCopyStates.Copied : OffsiteCopyStates.Missing;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Offsite backup location could not be read.");
            return OffsiteCopyStates.Missing;
        }
    }

    private static IEnumerable<string> BackupFileNames(string directory)
        => Directory.EnumerateFiles(directory, "backup-*.zip", SearchOption.TopDirectoryOnly)
            .Select(Path.GetFileName)
            .Where(x => x is not null && BackupStore.IsBackupFileName(x))
            .Select(x => x!)
            .OrderByDescending(BackupStore.SortKey);

    private void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Partial offsite backup copy could not be deleted.");
        }
    }
}
