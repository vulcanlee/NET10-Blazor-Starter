namespace MyProject.AccessDatas.Models;

/// <summary>
/// 網站執行紀錄（0.10.56 起）：網站程序每次啟動記一列，正常關閉（IIS 回收、重新部署、停止站台）時補上關閉時間。
/// 沒有關閉時間、又不是目前的程序，代表上次是當掉或被強制結束。
/// 給系統健康監控的「網站重啟」判定，以及比對作業系統事件是不是本網站的程序（依 <see cref="ProcessId"/>）。
/// 只保留 30 天（啟動時刪除），時間一律 UTC。
/// </summary>
public class HostRunLog
{
    public int Id { get; set; }

    /// <summary>主機名稱（同一個資料庫只會有一台主機，留著方便辨認）。</summary>
    public string MachineName { get; set; } = string.Empty;

    /// <summary>作業系統的程序 ID。</summary>
    public int ProcessId { get; set; }

    public DateTime StartedAtUtc { get; set; }

    /// <summary>正常關閉的時間；當掉或被強制結束時是 null。</summary>
    public DateTime? StoppedAtUtc { get; set; }
}
