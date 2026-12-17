namespace MyProject.Models.Systems;

public class SystemSettings
{
    public SystemInformation SystemInformation { get; set; } = new();
    public ExternalFileSystem ExternalFileSystem { get; set; } = new();
    public UploadSettings Upload { get; set; } = new();
}

public class UploadSettings
{
    /// <summary>
    /// 允許上傳的副檔名白名單（例如 ".pdf"）。
    /// 留空表示採用 <c>UploadFileTypePolicy</c> 的內建預設清單。
    /// </summary>
    public string[] AllowedExtensions { get; set; } = [];
}

public class SystemInformation
{
    public string SystemVersion { get; set; } = string.Empty;
    public string SystemName { get; set; } = string.Empty;
    public string SystemDescription { get; set; } = string.Empty;
}
public class ExternalFileSystem
{
    /// <summary>
    /// 資料根目錄（0.10.58 起）：系統備份把這個資料夾底下<b>全部</b>的目錄與檔案打包（使用者 2026/12/10 決定），
    /// 只排除 <see cref="BackupPath"/>（備份本身）、<see cref="AuditKeyPath"/>（刻意不進備份）與資料庫原檔（改放快照）。
    /// 其他資料目錄通常都在它底下；設在外面的也會另外打包。不可是磁碟根目錄、不可在 BackupPath 底下或網站目錄底下。
    /// 0.10.59 起其他路徑可寫成相對於它的相對路徑（例 <c>DB</c>），見 <see cref="ResolveRelativePaths"/>。
    /// </summary>
    public string DataRootPath { get; set; } = string.Empty;

    /// <summary>
    /// 把其他路徑中的相對路徑換算成 <see cref="DataRootPath"/> 底下的完整路徑（0.10.59 起，使用者 2026/12/11 決定）。
    /// 列舉所有名稱以 Path 結尾的字串屬性，日後新增的路徑自動適用；完整路徑照用，<c>..\X</c> 照一般規則換算（可落在根目錄外）。
    /// 根目錄不是完整路徑時不換算，留給啟動驗證報錯。
    /// </summary>
    public void ResolveRelativePaths()
    {
        foreach (var property in typeof(ExternalFileSystem).GetProperties())
        {
            if (property.PropertyType != typeof(string) || !property.Name.EndsWith("Path", StringComparison.Ordinal)
                || property.Name == nameof(DataRootPath) || !property.CanWrite)
            {
                continue;
            }

            property.SetValue(this, Resolve(DataRootPath, (string?)property.GetValue(this)));
        }
    }

    /// <summary>
    /// 單一路徑的換算：<paramref name="value"/> 是相對路徑（沒有磁碟或 <c>\</c> 開頭）且 <paramref name="root"/> 是完整路徑時，
    /// 回傳 <c>root\value</c> 的完整路徑；其他情況原樣回傳（<c>\DB</c>、<c>C:DB</c> 這類寫法交給驗證器擋）。
    /// </summary>
    public static string Resolve(string? root, string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || Path.IsPathRooted(value)
            || string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            return value ?? string.Empty;
        }

        return Path.GetFullPath(Path.Combine(root, value));
    }

    public string DatabasePath { get; set; } = string.Empty;
    public string DownloadPath { get; set; } = string.Empty;
    public string UploadPath { get; set; } = string.Empty;
    public string ProjectFilePath { get; set; } = string.Empty;

    /// <summary>
    /// 系統例外紀錄的堆疊檔案存放目錄。每一種例外只在首次發生時寫一個檔，
    /// 檔案生命週期一律經由 ExceptionStackFileStore 處理。
    /// </summary>
    public string ExceptionPath { get; set; } = string.Empty;

    /// <summary>
    /// Token 用量紀錄的原始 usage JSON 存放目錄。每次 LLM 呼叫一個檔，
    /// 檔案生命週期一律經由 TokenUsageRawStore 處理。
    /// ⚠️ 只存 usage 結構，絕不存提示詞或模型回應內文（完整內容只存在 <see cref="AiCallLogPath"/>）。
    /// </summary>
    public string TokenUsagePath { get; set; } = string.Empty;

    /// <summary>
    /// AI 對話紀錄的內容檔存放目錄（0.9.72 起）：每次 AI 呼叫一個檔，內含完整請求與回應。
    /// 結構為 <c>{root}/{yyyyMM}/{CallId}.json</c>；檔案生命週期一律經由 AiCallLogFileStore 處理。
    /// ⚠️ 內容含日誌、例外堆疊與使用者帳號，只供管理員查閱；
    /// 不要放在 DownloadPath 底下（下載暫存；設定驗證不允許各資料目錄互相重疊）。
    /// </summary>
    public string AiCallLogPath { get; set; } = string.Empty;

    /// <summary>
    /// Agent 對話的內容檔存放目錄（0.9.143 起）：每段對話一個檔，內含 MAF session、畫面上的對話紀錄與待核准的工具。
    /// 結構為 <c>{root}/{yyyyMM}/{ConversationId}.json</c>；檔案生命週期一律經由 AiAgentConversationFileStore 處理。
    /// ⚠️ 內容含使用者與 AI 的對話、工具查到的業務資料；不要放在 DownloadPath 底下（下載暫存；設定驗證不允許各資料目錄互相重疊）。
    /// </summary>
    public string AiAgentConversationPath { get; set; } = string.Empty;

    /// <summary>
    /// 稽核紀錄的詳細內容檔存放目錄（0.9.131 起）：修改前後差異、完整查詢條件這類長內容，
    /// 結構為 <c>{root}/{yyyyMM}/{Guid}.txt</c>；檔案生命週期一律經由 AuditContentFileStore 處理。
    /// ⚠️ 內容含舊值→新值（可能有 Email、姓名）與搜尋原文，只供管理員查閱；
    /// 不要放在 DownloadPath 底下（下載暫存；設定驗證不允許各資料目錄互相重疊）。
    /// </summary>
    public string AuditContentPath { get; set; } = string.Empty;

    /// <summary>
    /// 稽核紀錄防竄改金鑰的存放目錄（0.9.175 起）：<c>audit-hmac.key</c>（第一次寫稽核時自動產生）與
    /// <c>audit-chain-checkpoint.json</c>（每天的完整性檢查留下的檢查點）。
    /// ⚠️ <b>刻意不進系統備份</b>：金鑰和資料庫放在一起，拿到備份的人就能重算簽章。
    /// 必須和所有會被備份的資料夾（含 DataProtectionKeyPath）、BackupPath、DownloadPath 分開（設定驗證會擋）；
    /// 請另外離線保存一份，換主機時一起帶過去，否則舊紀錄只能顯示「金鑰不同」。
    /// </summary>
    public string AuditKeyPath { get; set; } = string.Empty;

    /// <summary>
    /// ASP.NET Core Data Protection 的金鑰環存放目錄。
    ///
    /// 存的是資料保護金鑰（加密兩步驟驗證密鑰、記住裝置與兩步驟驗證票證）。
    /// ⚠️ **這個目錄不見了，開了兩步驟驗證的人就無法登入、記住的裝置要重新驗證** —— 這些資料是用這裡的金鑰
    /// 加密的，金鑰換一批就全部解不開。0.9.39 之前完全沒有設定，金鑰落在使用者設定檔下，
    /// 在 IIS 應用程式集區未載入使用者設定檔時會退化成「只存在記憶體」，
    /// 於是每次回收都換一批。詳見正式部署與安全檢查清單。
    /// </summary>
    public string DataProtectionKeyPath { get; set; } = string.Empty;

    /// <summary>
    /// 系統備份 zip 的存放目錄（0.9.99 起）：資料庫快照加上整個資料根目錄（DataRootPath）與不在根目錄底下的資料目錄
    /// （專案附件、例外堆疊檔、Token 原始檔、AI 內容檔、稽核內容檔與 Data Protection 金鑰環）；不含備份本身與稽核金鑰。
    ///
    /// ⚠️ 備份含全部資料與金鑰環，拿到的人可以解開使用者的兩步驟驗證密鑰：目錄權限只給應用程式集區身分與管理員。
    /// 啟動驗證不允許它與其他任何資料目錄重疊（包括 <see cref="DownloadPath"/>；0.10.8 起它不再以靜態檔案對外提供，下載一律走一次性票證），
    /// 也不可放在網站目錄底下。
    /// </summary>
    public string BackupPath { get; set; } = string.Empty;
}

public class BootstrapSettings
{
    public string SupportAccount { get; set; } = "support";
    public string SupportName { get; set; } = "support";
    public string SupportEmail { get; set; } = "support";
    public string SupportPassword { get; set; } = "support";
}
