using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 版本衝突時「載入最新資料並保留我的修改」的合併規則（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定）。
///
/// 以開窗時的原本、我現在的內容、伺服器最新的內容三份做比對，逐一比**頂層屬性**：
/// <list type="bullet">
/// <item>我改過（我的≠原本）→ 留我的。</item>
/// <item>我沒改 → 換成最新的（版本號、更新時間這類我不會動的欄位自然取最新，再存一次就不會再衝突）。</item>
/// <item>兩邊都改、而且改得不一樣 → 仍以我的為準，列進 <see cref="StaleEditMergeResult{T}.BothChanged"/> 讓畫面告訴使用者。</item>
/// </list>
/// 清單（例如適用團隊）整個當成一個值比較，不逐項合併。比對用 JSON 而不是模型自己實作相等，理由同 <see cref="FormDirtyTracker"/>。
/// </summary>
public static class StaleEditMerge
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        ReferenceHandler = ReferenceHandler.IgnoreCycles,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        WriteIndented = false,
    };

    /// <summary>模型的 JSON（以執行時型別序列化；以 object 為靜態型別只會得到 "{}"）。</summary>
    public static string ToJson(object? model)
        => JsonSerializer.Serialize(model, model?.GetType() ?? typeof(object), Options);

    /// <summary>以 <paramref name="originalJson"/>（開窗時的模型）為準，把 <paramref name="mine"/> 的修改套到 <paramref name="latest"/> 上。</summary>
    public static StaleEditMergeResult<T> Rebase<T>(string originalJson, T mine, T latest)
        where T : class
    {
        var original = JsonNode.Parse(originalJson) as JsonObject ?? [];
        var mineObject = JsonSerializer.SerializeToNode(mine, typeof(T), Options) as JsonObject ?? [];
        var latestObject = JsonSerializer.SerializeToNode(latest, typeof(T), Options) as JsonObject ?? [];

        // 唯讀的衍生屬性（例如 TeamsText）跟著來源屬性變，不算使用者改的欄位，也寫不回去。
        var writable = Options.GetTypeInfo(typeof(T)).Properties.Where(x => x.Set is not null).Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        var merged = new JsonObject();
        var keptMine = new List<string>();
        var bothChanged = new List<string>();
        foreach (var (name, latestValue) in latestObject)
        {
            if (!writable.Contains(name))
            {
                continue;
            }

            original.TryGetPropertyValue(name, out var originalValue);
            mineObject.TryGetPropertyValue(name, out var mineValue);
            if (JsonNode.DeepEquals(originalValue, mineValue))
            {
                merged[name] = latestValue?.DeepClone();
                continue;
            }

            merged[name] = mineValue?.DeepClone();
            keptMine.Add(name);
            if (!JsonNode.DeepEquals(originalValue, latestValue) && !JsonNode.DeepEquals(mineValue, latestValue))
            {
                bothChanged.Add(name);
            }
        }

        var result = merged.Deserialize<T>(Options) ?? latest;
        return new StaleEditMergeResult<T>(result, keptMine, bothChanged);
    }
}

/// <summary>合併的結果：<see cref="KeptMine"/> 是保留我的值的屬性，<see cref="BothChanged"/> 是兩邊都改過的屬性（屬性名稱）。</summary>
public sealed record StaleEditMergeResult<T>(T Merged, IReadOnlyList<string> KeptMine, IReadOnlyList<string> BothChanged);
