using Microsoft.Extensions.Options;
using MyProject.Models.Systems;

namespace MyProject.Web.Configuration.Validation;

/// <summary>
/// <c>BackupSettings</c> 的跨區段規則（0.10.52 起；欄位範圍仍由 DataAnnotations 檢查）。
///
/// <c>OffsiteCopyPath</c> 有填時必須是完整路徑（含磁碟機代號或 UNC），而且不可與任何資料目錄（含 <c>BackupPath</c>）重疊、
/// 也不可在網站目錄底下：異地複製的目的是「另一個地方」，放在同一棵目錄樹就失去意義，還會被打包進下一份備份。
/// </summary>
public sealed class BackupSettingsValidator : IValidateOptions<BackupSettings>
{
    private const string Key = "BackupSettings:OffsiteCopyPath";

    private readonly IOptions<SystemSettings> systemSettings;

    public BackupSettingsValidator(IOptions<SystemSettings> systemSettings)
    {
        this.systemSettings = systemSettings;
    }

    public ValidateOptionsResult Validate(string? name, BackupSettings options)
    {
        var errors = new OptionsErrors();
        if (string.IsNullOrWhiteSpace(options.OffsiteCopyPath))
        {
            return errors.ToResult();
        }

        if (!Path.IsPathFullyQualified(options.OffsiteCopyPath))
        {
            errors.Add(Key, "必須是完整路徑（含磁碟機代號或 UNC，例如 \\\\nas\\backup\\MyProject），或留空表示不做異地複製。");
            return errors.ToResult();
        }

        var offsite = SystemSettingsValidator.Normalize(options.OffsiteCopyPath);
        var paths = systemSettings.Value.ExternalFileSystem;
        var others = new (string Name, string Value)[]
        {
            (nameof(paths.BackupPath), paths.BackupPath),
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

        foreach (var (field, value) in others.Where(x => Path.IsPathFullyQualified(x.Value)))
        {
            var other = SystemSettingsValidator.Normalize(value);
            if (SystemSettingsValidator.IsSameOrInside(offsite, other) || SystemSettingsValidator.IsSameOrInside(other, offsite))
            {
                errors.Add(Key, $"不可與 {field} 重疊（相同、位於其下或包含它）。異地複製要放在另一顆磁碟或另一台機器。");
            }
        }

        if (SystemSettingsValidator.IsSameOrInside(offsite, SystemSettingsValidator.Normalize(AppContext.BaseDirectory)))
        {
            errors.Add(Key, "不可放在網站目錄底下（重新部署會覆蓋或刪除，也可能被當成網站內容提供）。");
        }

        return errors.ToResult();
    }
}
