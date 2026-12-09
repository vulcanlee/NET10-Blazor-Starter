using System.ComponentModel.DataAnnotations;

namespace MyProject.Web.Configuration;

/// <summary>
/// 系統備份（0.9.99 起）。備份目錄在 <c>SystemSettings:ExternalFileSystem:BackupPath</c>，執行時間在 <c>ScheduledJobSettings:Jobs:SystemBackup</c>。
/// 兩個欄位都可在「系統參數」頁覆寫。
/// </summary>
public class BackupSettings
{
    public const string SectionName = "BackupSettings";

    /// <summary>保留最新幾份備份；0＝不自動刪除舊備份。只在備份成功之後才刪（失敗不可輪掉好的備份）。</summary>
    [Range(0, 365)]
    public int KeepCount { get; set; } = 7;

    /// <summary>
    /// 是否一併備份 AI 對話紀錄的內容檔。預設不備份：內容含日誌與例外堆疊、本來就只保留 90 天、檔案又大。
    /// </summary>
    public bool IncludeAiCallLogs { get; set; }

    /// <summary>
    /// 是否一併備份 Agent 對話的內容檔（0.9.143 起）。預設不備份：內容是使用者與 AI 的對話、本來就會依保留天數過期。
    /// 不備份時，還原後「我的對話」清單仍在，但點開會提示內容已不存在。
    /// </summary>
    public bool IncludeAiAgentConversations { get; set; }

    /// <summary>
    /// 異地複製（0.10.52 起）：每次備份成功後把備份檔複製到這裡（另一顆磁碟或 <c>\\server\share</c>），比對 SHA-256 相同才算完成，
    /// 並依 <see cref="KeepCount"/> 輪替。空白＝不複製。只能在設定檔改（不開放系統參數頁：把備份導到任意位置等於把資料送出去）。
    /// 複製失敗時備份作業記為失敗（本機備份仍保留），讓排程失敗通知寄出。驗證規則見 <c>BackupSettingsValidator</c>。
    /// </summary>
    public string OffsiteCopyPath { get; set; } = string.Empty;
}
