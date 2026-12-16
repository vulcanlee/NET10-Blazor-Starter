using System.ComponentModel.DataAnnotations;

namespace MyProject.Dtos.Admins;

/// <summary>
/// 系統健康監控頁（0.10.6 起，WASM 遷移 M7，<c>GET api/v1/system-health</c>）：健康報告與寄信測試區的設定。
/// ⚠️ 每次讀取都會執行全部檢查，AI 已設定時「LLM API」一項會真的呼叫模型（產生費用，記進 Token 用量）。
/// </summary>
public class SystemHealthReportDto
{
    /// <summary>檢查時間（伺服器本地時間，不帶時差）。</summary>
    public DateTime CheckedAtLocal { get; set; }

    public int Score { get; set; }

    /// <summary>Healthy、Degraded、Unhealthy。</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Green、Yellow、Red。</summary>
    public string Light { get; set; } = string.Empty;

    public List<SystemHealthItemDto> Items { get; set; } = [];

    /// <summary>寄信功能是否啟用（Provider 不是 None）。</summary>
    public bool IsEmailEnabled { get; set; }

    /// <summary>畫面上的寄送方式文字，例如「正式寄信（Smtp）」「未啟用（None）」。</summary>
    public string EmailProviderText { get; set; } = string.Empty;

    /// <summary>測試信收件者的預設值（目前使用者的 Email）。</summary>
    public string? DefaultTestEmailTo { get; set; }

    /// <summary>主機資源明細（磁碟機與網路介面）。</summary>
    public SystemHealthHostResourcesDto HostResources { get; set; } = new();
}

/// <summary>主機資源明細：CPU、記憶體已在檢查項目卡片裡，這裡放磁碟機與網路介面的表格。</summary>
public class SystemHealthHostResourcesDto
{
    /// <summary>先列評分的磁碟，再列其他本機硬碟（不評分）。</summary>
    public List<SystemHealthDriveDto> Drives { get; set; } = [];

    /// <summary>啟用中的網卡（只顯示、不評分）。</summary>
    public List<SystemHealthNetworkDto> NetworkInterfaces { get; set; } = [];

    /// <summary>網路平均速率的取樣範圍文字，例如「近 5 分鐘」；還沒有取樣時為空字串。</summary>
    public string NetworkWindowText { get; set; } = string.Empty;

    /// <summary>最近 7 天需要注意的作業系統事件（0.10.56 起），最新的在前，最多 30 筆。</summary>
    public List<SystemHealthOsEventDto> OsEvents { get; set; } = [];

    /// <summary>讀不到事件記錄的原因（非 Windows、沒有權限）；讀得到時為 null。</summary>
    public string? OsEventsUnavailable { get; set; }

    /// <summary>最近 7 天符合條件的事件總數（可能多於 <see cref="OsEvents"/> 列出的筆數）。</summary>
    public int OsEventTotal { get; set; }

    /// <summary>作業系統與網站程序的基本資訊（0.10.56 起，只顯示）：依顯示順序的「名稱、值」。</summary>
    public List<SystemHealthInfoRowDto> SystemInfo { get; set; } = [];
}

/// <summary>一列「名稱、值」。</summary>
public class SystemHealthInfoRowDto
{
    public string Name { get; set; } = string.Empty;

    public string Value { get; set; } = string.Empty;

    /// <summary>值需要注意時為 true（例如有更新等待重新開機），畫面以警示色顯示。</summary>
    public bool NeedsAttention { get; set; }
}

/// <summary>一筆作業系統事件。</summary>
public class SystemHealthOsEventDto
{
    /// <summary>伺服器本地時間（不帶時差）。</summary>
    public DateTime TimeLocal { get; set; }

    /// <summary>分類，例如「本網站程序當掉」。</summary>
    public string Kind { get; set; } = string.Empty;

    /// <summary>24 小時內是異常、其餘是警示時的燈號：Red、Yellow。</summary>
    public string Light { get; set; } = string.Empty;

    /// <summary>System、Application。</summary>
    public string Log { get; set; } = string.Empty;

    public string Provider { get; set; } = string.Empty;

    public int EventId { get; set; }

    /// <summary>訊息摘要（最多 200 字）；來源的訊息檔不在主機上時是空字串。</summary>
    public string Message { get; set; } = string.Empty;
}

/// <summary>一顆磁碟。</summary>
public class SystemHealthDriveDto
{
    /// <summary>磁碟根目錄；讀不到時是設定的路徑。</summary>
    public string Root { get; set; } = string.Empty;

    /// <summary>放在這顆磁碟上的東西（程式、資料庫、各資料目錄）；不評分的磁碟是空的。</summary>
    public List<string> Purposes { get; set; } = [];

    /// <summary>讀不到時為 null。</summary>
    public long? TotalBytes { get; set; }

    public long? FreeBytes { get; set; }

    public double? FreePercent { get; set; }

    public bool IsScored { get; set; }

    /// <summary>Healthy、Degraded、Unhealthy（不評分的磁碟一律 Healthy）。</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Green、Yellow、Red。</summary>
    public string Light { get; set; } = string.Empty;
}

/// <summary>一張網卡的平均流量。</summary>
public class SystemHealthNetworkDto
{
    public string Name { get; set; } = string.Empty;

    /// <summary>連線速度（bit/s）；讀不到為 0 以下。</summary>
    public long SpeedBitsPerSecond { get; set; }

    public double ReceiveBytesPerSecond { get; set; }

    public double SendBytesPerSecond { get; set; }
}

/// <summary>一個檢查項目。</summary>
public class SystemHealthItemDto
{
    public string Name { get; set; } = string.Empty;

    public string Category { get; set; } = string.Empty;

    public int Weight { get; set; }

    /// <summary>Healthy、Degraded、Unhealthy。</summary>
    public string Status { get; set; } = string.Empty;

    /// <summary>Green、Yellow、Red。</summary>
    public string Light { get; set; } = string.Empty;

    public string Evidence { get; set; } = string.Empty;

    public string? FailureMessage { get; set; }
}

/// <summary>最近 24 小時 WARN 以上日誌（<c>GET api/v1/system-health/warn-logs</c>）；讀取失敗只影響這一區，訊息放在 <see cref="EmptyText"/>。</summary>
public class SystemHealthWarnLogsDto
{
    /// <summary>新到舊。</summary>
    public List<LogEntryDto> Entries { get; set; } = [];

    /// <summary>區間與筆數的摘要；讀取失敗時為空字串。</summary>
    public string Message { get; set; } = string.Empty;

    /// <summary>沒有資料時顯示的文字（含讀取失敗的原因與錯誤追蹤碼）。</summary>
    public string EmptyText { get; set; } = string.Empty;

    public List<string> Warnings { get; set; } = [];
}

/// <summary>寄出測試信（<c>POST api/v1/system-health/test-email</c>）。</summary>
public class SystemHealthTestEmailRequestDto
{
    [MaxLength(320, ErrorMessage = "收件者 Email 不可超過 320 個字。")]
    public string? To { get; set; }
}

/// <summary>測試信、測試通知的結果：成功或失敗都以 200 回傳，畫面依 <see cref="Success"/> 顯示綠色或紅色的結果列（與 Server 版相同）。</summary>
public class SystemHealthTestResultDto
{
    public bool Success { get; set; }

    public string Message { get; set; } = string.Empty;
}
