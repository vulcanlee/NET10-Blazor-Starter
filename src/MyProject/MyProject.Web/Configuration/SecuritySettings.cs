namespace MyProject.Web.Configuration;

public class SecuritySettings
{
    public const string SectionName = "Security";

    public bool? ReturnExceptionDetails { get; set; }

    /// <summary>
    /// 是否把 http 自動轉到 https，並在 https 回應送 HSTS（0.10.78 起，預設 false）。
    /// 關閉時 http 與 https 各自都能開（例如 <c>http://192.168.1.10:8095</c>），不會因憑證問題讓第一次開的人打不開。
    /// ⚠️ 開啟前要確認 https 繫結與憑證有效：自簽、過期或名稱不符時，用 http 開的使用者被轉過去也會打不開；
    /// 只有 http 繫結（找不到 https 連接埠）時不會轉址。
    /// </summary>
    public bool RedirectToHttps { get; set; }
}
