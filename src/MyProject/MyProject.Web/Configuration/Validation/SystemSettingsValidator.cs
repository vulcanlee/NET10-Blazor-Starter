using Microsoft.Extensions.Options;
using MyProject.Models.Systems;
using MyProject.Share.Helpers;

namespace MyProject.Web.Configuration.Validation;

/// <summary>
/// <c>SystemSettings</c>：外部目錄的路徑與系統名稱。
///
/// 路徑留空時沒有任何錯誤，而是靜默地用錯地方：<c>DatabasePath</c> 空白 → 資料庫建在工作目錄；
/// <c>ExceptionPath</c>／<c>TokenUsagePath</c>／<c>AiCallLogPath</c> 空白 → 檔案存放器直接跳過寫入。
/// 相對路徑則會隨工作目錄漂移（IIS 的工作目錄不是網站目錄）：0.10.59 起其他路徑可寫相對於 `DataRootPath` 的路徑，
/// 由 `PostConfigure` 在驗證前換算成完整路徑（`ExternalFileSystem.ResolveRelativePaths`），這裡看到的相對路徑都是沒換算成功的。
/// </summary>
public sealed class SystemSettingsValidator : IValidateOptions<SystemSettings>
{
    public ValidateOptionsResult Validate(string? name, SystemSettings options)
    {
        var errors = new OptionsErrors();
        var paths = options.ExternalFileSystem;

        RequirePath(errors, nameof(paths.DatabasePath), paths.DatabasePath);
        RequirePath(errors, nameof(paths.DownloadPath), paths.DownloadPath);
        RequirePath(errors, nameof(paths.UploadPath), paths.UploadPath);
        RequirePath(errors, nameof(paths.ProjectFilePath), paths.ProjectFilePath);
        RequirePath(errors, nameof(paths.ExceptionPath), paths.ExceptionPath);
        RequirePath(errors, nameof(paths.TokenUsagePath), paths.TokenUsagePath);
        RequirePath(errors, nameof(paths.AiCallLogPath), paths.AiCallLogPath);
        RequirePath(errors, nameof(paths.AiAgentConversationPath), paths.AiAgentConversationPath);
        RequirePath(errors, nameof(paths.AuditContentPath), paths.AuditContentPath);
        RequirePath(errors, nameof(paths.DataProtectionKeyPath), paths.DataProtectionKeyPath);
        RequirePath(errors, nameof(paths.BackupPath), paths.BackupPath);
        RequirePath(errors, nameof(paths.AuditKeyPath), paths.AuditKeyPath);
        RequirePath(errors, nameof(paths.DataRootPath), paths.DataRootPath);
        RequireBackupPathIsolated(errors, paths);
        RequireAuditKeyPathIsolated(errors, paths);
        RequireDataRootPathUsable(errors, paths);

        errors.RequireText(
            "SystemSettings:SystemInformation:SystemName",
            options.SystemInformation.SystemName,
            "它是瀏覽器分頁標題與側邊欄的系統名稱。");

        return errors.ToResult();
    }

    /// <summary>
    /// 備份目錄不可與其他資料目錄重疊（相等、位於其下、或包含它們）：備份含全部資料與金鑰環，放進下載目錄就等於公開，
    /// 包含資料目錄則會把備份本身也打包進下一份備份。也不可在網站目錄底下（重新部署會被覆蓋或刪除）。
    /// </summary>
    private static void RequireBackupPathIsolated(OptionsErrors errors, ExternalFileSystem paths)
    {
        const string key = "SystemSettings:ExternalFileSystem:BackupPath";
        if (!Path.IsPathFullyQualified(paths.BackupPath))
        {
            return;
        }

        var backup = Normalize(paths.BackupPath);
        var others = new (string Name, string Value)[]
        {
            (nameof(paths.DatabasePath), paths.DatabasePath),
            (nameof(paths.DownloadPath), paths.DownloadPath),
            (nameof(paths.UploadPath), paths.UploadPath),
            (nameof(paths.ProjectFilePath), paths.ProjectFilePath),
            (nameof(paths.ExceptionPath), paths.ExceptionPath),
            (nameof(paths.TokenUsagePath), paths.TokenUsagePath),
            (nameof(paths.AiCallLogPath), paths.AiCallLogPath),
            (nameof(paths.AiAgentConversationPath), paths.AiAgentConversationPath),
            (nameof(paths.AuditContentPath), paths.AuditContentPath),
            (nameof(paths.DataProtectionKeyPath), paths.DataProtectionKeyPath),
            (nameof(paths.AuditKeyPath), paths.AuditKeyPath),
        };

        foreach (var (name, value) in others.Where(x => Path.IsPathFullyQualified(x.Value)))
        {
            var other = Normalize(value);
            if (IsSameOrInside(backup, other) || IsSameOrInside(other, backup))
            {
                errors.Add(key, $"不可與 {name} 重疊（相同、位於其下或包含它）。備份含全部資料與金鑰環，請放在獨立的目錄。");
            }
        }

        if (IsSameOrInside(backup, Normalize(AppContext.BaseDirectory)))
        {
            errors.Add(key, "不可放在網站目錄底下（重新部署會覆蓋或刪除，也可能被當成網站內容提供）。");
        }
    }

    /// <summary>
    /// 稽核金鑰目錄（0.9.175 起）不可與其他資料目錄重疊：那些目錄會被系統備份整個打包（金鑰進了備份，拿到備份的人就能重算簽章），
    /// 或以靜態檔案對外提供（DownloadPath）。也不可在網站目錄底下。和 BackupPath 的重疊由 <see cref="RequireBackupPathIsolated"/> 檢查。
    /// </summary>
    private static void RequireAuditKeyPathIsolated(OptionsErrors errors, ExternalFileSystem paths)
    {
        const string key = "SystemSettings:ExternalFileSystem:AuditKeyPath";
        if (!Path.IsPathFullyQualified(paths.AuditKeyPath))
        {
            return;
        }

        var auditKey = Normalize(paths.AuditKeyPath);
        var others = new (string Name, string Value)[]
        {
            (nameof(paths.DatabasePath), paths.DatabasePath),
            (nameof(paths.DownloadPath), paths.DownloadPath),
            (nameof(paths.UploadPath), paths.UploadPath),
            (nameof(paths.ProjectFilePath), paths.ProjectFilePath),
            (nameof(paths.ExceptionPath), paths.ExceptionPath),
            (nameof(paths.TokenUsagePath), paths.TokenUsagePath),
            (nameof(paths.AiCallLogPath), paths.AiCallLogPath),
            (nameof(paths.AiAgentConversationPath), paths.AiAgentConversationPath),
            (nameof(paths.AuditContentPath), paths.AuditContentPath),
            (nameof(paths.DataProtectionKeyPath), paths.DataProtectionKeyPath),
        };

        foreach (var (name, value) in others.Where(x => Path.IsPathFullyQualified(x.Value)))
        {
            var other = Normalize(value);
            if (IsSameOrInside(auditKey, other) || IsSameOrInside(other, auditKey))
            {
                errors.Add(key, $"不可與 {name} 重疊（相同、位於其下或包含它）。稽核金鑰刻意不進備份，請放在獨立的目錄。");
            }
        }

        if (IsSameOrInside(auditKey, Normalize(AppContext.BaseDirectory)))
        {
            errors.Add(key, "不可放在網站目錄底下（重新部署會覆蓋或刪除，也可能被當成網站內容提供）。");
        }
    }

    /// <summary>
    /// 資料根目錄（0.10.58 起）：系統備份會把它底下全部打包，所以其他資料目錄在它底下是正常的（不算重疊）；
    /// 但它不可是磁碟根目錄（會把整顆磁碟打包）、不可在 BackupPath 或 AuditKeyPath 底下（或相同），也不可在網站目錄底下。
    /// BackupPath、AuditKeyPath 在它底下沒關係，備份時會排除。
    /// </summary>
    private static void RequireDataRootPathUsable(OptionsErrors errors, ExternalFileSystem paths)
    {
        const string key = "SystemSettings:ExternalFileSystem:DataRootPath";
        if (!Path.IsPathFullyQualified(paths.DataRootPath))
        {
            return;
        }

        var dataRoot = Normalize(paths.DataRootPath);
        if (string.Equals(dataRoot, Path.TrimEndingDirectorySeparator(Path.GetPathRoot(dataRoot) ?? string.Empty), PathComparison.Current))
        {
            errors.Add(key, "不可是磁碟根目錄（備份會把整顆磁碟打包）。請指定一個專用的資料夾，例如 C:\\Data\\MyProject。");
        }

        var excluded = new (string Name, string Value)[]
        {
            (nameof(paths.BackupPath), paths.BackupPath),
            (nameof(paths.AuditKeyPath), paths.AuditKeyPath),
        };
        foreach (var (name, value) in excluded.Where(x => Path.IsPathFullyQualified(x.Value)))
        {
            if (IsSameOrInside(dataRoot, Normalize(value)))
            {
                errors.Add(key, $"不可與 {name} 相同或位於其下（那個資料夾不進備份）。");
            }
        }

        if (IsSameOrInside(dataRoot, Normalize(AppContext.BaseDirectory)))
        {
            errors.Add(key, "不可放在網站目錄底下（重新部署會覆蓋或刪除，也可能被當成網站內容提供）。");
        }
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));

    /// <summary>
    /// <paramref name="path"/> 等於 <paramref name="root"/> 或位於其下（以分隔字元判斷，<c>C:\a\Backup2</c> 不算在 <c>C:\a\Backup</c> 底下）；
    /// 大小寫依作業系統（0.10.47 起 <see cref="PathComparison"/>）。
    /// </summary>
    private static bool IsSameOrInside(string path, string root)
        => string.Equals(path, root, PathComparison.Current)
            || path.StartsWith(root + Path.DirectorySeparatorChar, PathComparison.Current);

    private static void RequirePath(OptionsErrors errors, string field, string value)
    {
        var key = $"SystemSettings:ExternalFileSystem:{field}";
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add(key, field == nameof(ExternalFileSystem.DataRootPath)
                ? "不可留空。請填寫完整路徑，例如 C:\\Data\\MyProject。"
                : "不可留空。請填寫相對於 DataRootPath 的路徑（例如 DB）或完整路徑。");
        }
        else if (!Path.IsPathRooted(value) && field != nameof(ExternalFileSystem.DataRootPath))
        {
            errors.Add(key, $"「{value}」是相對路徑，以 SystemSettings:ExternalFileSystem:DataRootPath 為基準換算，但 DataRootPath 沒有設成完整路徑；請先設定 DataRootPath。");
        }
        else if (!Path.IsPathFullyQualified(value))
        {
            errors.Add(key, $"必須是完整路徑（含磁碟機代號或 UNC），目前是「{value}」。相對路徑會隨工作目錄改變，IIS 下尤其容易寫錯地方。"
                + (field == nameof(ExternalFileSystem.DataRootPath) ? "" : "也可以寫相對於 DataRootPath 的路徑（例如 DB，開頭不要有 \\ 或磁碟機代號）。"));
        }
    }
}
