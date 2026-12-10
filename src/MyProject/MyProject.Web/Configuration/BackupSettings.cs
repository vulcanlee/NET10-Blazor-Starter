using System.ComponentModel.DataAnnotations;

namespace MyProject.Web.Configuration;

/// <summary>
/// 系統備份（0.9.99 起）。備份目錄在 <c>SystemSettings:ExternalFileSystem:BackupPath</c>，執行時間在 <c>ScheduledJobSettings:Jobs:SystemBackup</c>。
/// 保留份數可在「系統參數」頁覆寫。備份範圍是 <c>ExternalFileSystem:DataRootPath</c> 底下全部（0.10.58 起，
/// 之前的「備份 AI 對話內容」「備份 Agent 對話」兩個開關已移除，一律備份）。
/// </summary>
public class BackupSettings
{
    public const string SectionName = "BackupSettings";

    /// <summary>保留最新幾份備份；0＝不自動刪除舊備份。只在備份成功之後才刪（失敗不可輪掉好的備份）。</summary>
    [Range(0, 365)]
    public int KeepCount { get; set; } = 7;
}
