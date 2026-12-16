using MyProject.Models.Systems;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 技術值的白話說法（0.10.73 起，可用性報告 S3）：管理員以一般行政人員為主，畫面「中文為主、原文為輔」，
/// 認得的值寫成「正式環境（Production）」，認不得的照原樣顯示。日誌等級見 <c>LogLevelRankHelper.ToDisplayText</c>、
/// 排程時間見 <see cref="CronText"/>。PlainLanguageConventionTests 守門畫面上不直接出現技術字。
/// </summary>
public static class PlainTerms
{
    /// <summary>執行環境：「正式環境（Production）」。</summary>
    public static string Environment(string? name) => name switch
    {
        "Production" => "正式環境（Production）",
        "Staging" => "測試環境（Staging）",
        "Development" => "開發環境（Development）",
        _ => name ?? string.Empty,
    };

    /// <summary>已運作時間：「3 天 4 小時 5 分」（不到 1 分鐘顯示「不到 1 分鐘」；天數為 0 時省略）。</summary>
    public static string Duration(TimeSpan span)
    {
        if (span < TimeSpan.FromMinutes(1))
        {
            return "不到 1 分鐘";
        }

        var parts = new List<string>();
        if (span.Days > 0)
        {
            parts.Add($"{span.Days} 天");
        }

        if (span.Days > 0 || span.Hours > 0)
        {
            parts.Add($"{span.Hours} 小時");
        }

        parts.Add($"{span.Minutes} 分");
        return string.Join(" ", parts);
    }

    /// <summary>AI 呼叫的類型：「對話（Chat）」。</summary>
    public static string AiCallKind(string? kind) => kind switch
    {
        TokenUsageCallKinds.Chat => "對話（Chat）",
        _ => kind ?? string.Empty,
    };
}
