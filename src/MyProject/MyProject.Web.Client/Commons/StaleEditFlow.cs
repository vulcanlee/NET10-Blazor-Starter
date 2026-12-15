using AntDesign;
using MyProject.Dtos.Commons;
using MyProject.Models.Systems;
using MyProject.Web.Client.Api;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 存檔遇到版本衝突（別人在你開窗後改過或刪除這一筆）時的共用流程（0.10.68 起，可用性報告 P2，使用者 2026/12/14 決定）。
///
/// 以前只跳「請關閉視窗、重新開啟後再編輯」，重開窗剛打的內容全丟。現在窗不關：先問要不要「載入最新資料」，
/// 載入後以 <see cref="StaleEditMerge"/> 合併——你改過的欄位保留你的值，其他欄位換成最新的值（版本號也換成最新的，再存就不會再衝突）；
/// 兩邊都改的欄位仍以你的為準並列出。讀回時這一筆已被刪除，就說明無法儲存，窗仍不關，內容還在。
///
/// 用法（存檔失敗時）：
/// <code>
/// if (StaleEditFlow.IsStale(actionResult))
/// {
///     if (await StaleEditFlow.ReloadAsync(ModalService, NotificationService, Logger, actionResult.Message, CurrentRecord,
///             async () => StaleLatest.From(await Api.GetAsync(CurrentRecord.Id), XxxDtoMapper.ToModel),
///             dirtyTracker.Rebase, FieldLabels) is { } merged)
///     {
///         CurrentRecord = merged;
///     }
///     return false;
/// }
/// </code>
/// <c>UnsavedChangesConventionTests</c> 守門：送版本號存檔的檢視都要經過這裡。
/// </summary>
public static class StaleEditFlow
{
    public const string Title = "別人剛改過這筆資料";
    public const string ReloadText = "載入最新資料";
    public const string LaterText = "稍後再說";
    public const string DeletedMessage = "這筆資料已被其他人刪除，無法儲存。你輸入的內容還在視窗裡，可以先複製再關閉。";

    /// <summary>存檔失敗的原因是不是版本衝突（伺服器回 409＋<see cref="ApiErrorCodes.StaleVersion"/>）。</summary>
    public static bool IsStale(VerifyRecordResult result) => !result.Success && result.Kind == VerifyRecordErrorKind.StaleVersion;

    /// <summary><see cref="IsStale(VerifyRecordResult)"/> 的 <see cref="ApiResult{T}"/> 版本（提示詞、系統參數直接拿 API 結果）。</summary>
    public static bool IsStale<T>(ApiResult<T> result) => !result.Success && result.ErrorCode == ApiErrorCodes.StaleVersion;

    /// <summary>
    /// 問使用者要不要載入最新資料；同意就讀回並合併。回傳合併後的模型（要交給表單），使用者不要、讀不到或已被刪除時回 null（表單不動）。
    /// </summary>
    /// <param name="serverMessage">伺服器的衝突訊息（「這筆資料在你編輯期間已被其他人修改或刪除。」）。</param>
    /// <param name="mine">表單目前的內容。</param>
    /// <param name="loadLatest">讀回伺服器最新的這一筆（CRUD 頁用 <c>Api.GetAsync(id)</c> 經 <see cref="StaleLatest.From{TDto, T}"/> 轉換）。</param>
    /// <param name="rebase">合併：有 <see cref="FormDirtyTracker"/> 的頁面傳 <c>dirtyTracker.Rebase</c>，其他頁面以開窗時的 JSON 呼叫 <see cref="StaleEditMerge.Rebase{T}"/>。</param>
    /// <param name="fieldLabels">屬性名稱→畫面上的欄位名稱，用來說出「兩邊都改過」的是哪幾欄。</param>
    public static async Task<T?> ReloadAsync<T>(
        ModalService modalService,
        NotificationService notificationService,
        ILogger logger,
        string serverMessage,
        T mine,
        Func<Task<StaleLatest<T>>> loadLatest,
        Func<T, T, StaleEditMergeResult<T>> rebase,
        IReadOnlyDictionary<string, string> fieldLabels)
        where T : class
    {
        if (!await AskReloadAsync(modalService, logger, serverMessage, "你改過的欄位保留你的值，其他欄位換成最新的值，檢查後再按一次「儲存」。", typeof(T).Name))
        {
            return null;
        }

        var latest = await loadLatest();
        if (latest.NotFound)
        {
            logger.LogWarning("Stale edit reload found the record deleted. Model={Model}", typeof(T).Name);
            ViewNotification.Error(notificationService, DeletedMessage);
            return null;
        }

        if (latest.Value is null)
        {
            ViewNotification.Error(notificationService, "讀取最新資料失敗：" + latest.Error);
            return null;
        }

        var merged = rebase(mine, latest.Value);
        logger.LogInformation(
            "Stale edit reloaded. Model={Model}, KeptMine={KeptMine}, BothChanged={BothChanged}",
            typeof(T).Name, merged.KeptMine.Count, string.Join(",", merged.BothChanged));
        if (BothChangedText(merged, fieldLabels) is { } both)
        {
            // 兩邊都改過：不自動關閉，使用者要看清楚是哪幾欄。
            ViewNotification.Caution(notificationService, $"已載入最新資料，{MergedSummary(merged, fieldLabels)}其中{both}對方也改過，目前是你的值，請確認後再按「儲存」。");
        }
        else
        {
            ViewNotification.Info(notificationService, $"已載入最新資料，{MergedSummary(merged, fieldLabels)}請確認後再按「儲存」。");
        }

        return merged.Merged;
    }

    /// <summary>
    /// 先問使用者要不要載入最新資料（回 true＝要）。只有一個值的視窗（提示詞、系統參數）直接用它，自己讀回最新的版本號。
    /// <paramref name="howItWorks"/>：載入後會怎樣（接在「按「載入最新資料」會讀回最新的內容：」後面）。
    /// </summary>
    public static async Task<bool> AskReloadAsync(ModalService modalService, ILogger logger, string serverMessage, string howItWorks, string model)
    {
        logger.LogWarning("Save rejected because the record was changed by someone else. Model={Model}", model);
        var reload = await ConfirmDialog.AskAsync(
            modalService,
            Title,
            $"{serverMessage}按「{ReloadText}」會讀回最新的內容：{howItWorks}",
            ReloadText,
            LaterText);
        if (!reload)
        {
            logger.LogDebug("Stale edit reload declined. Model={Model}", model);
        }

        return reload;
    }

    /// <summary>合併結果的一句說明（給 Info 通知）。</summary>
    public static string MergedSummary<T>(StaleEditMergeResult<T> merged, IReadOnlyDictionary<string, string> fieldLabels)
    {
        var kept = merged.KeptMine.Where(fieldLabels.ContainsKey).Select(x => $"「{fieldLabels[x]}」").Distinct().ToList();
        return kept.Count == 0 ? "你沒有改到的欄位都換成了最新的值，" : $"保留了你改的{string.Join("", kept)}，其他欄位換成最新的值，";
    }

    /// <summary>兩邊都改過的欄位（「「名稱」「描述」」）；沒有時回 null。不在 <paramref name="fieldLabels"/> 裡的屬性寫成「其他欄位」。</summary>
    public static string? BothChangedText<T>(StaleEditMergeResult<T> merged, IReadOnlyDictionary<string, string> fieldLabels)
    {
        if (merged.BothChanged.Count == 0)
        {
            return null;
        }

        var labels = merged.BothChanged.Select(x => fieldLabels.TryGetValue(x, out var label) ? $"「{label}」" : "「其他欄位」").Distinct().ToList();
        return string.Join("", labels);
    }
}

/// <summary>讀回最新資料的結果：<see cref="Value"/> 有值＝成功；<see cref="NotFound"/>＝已被刪除；其他失敗看 <see cref="Error"/>。</summary>
public sealed record StaleLatest<T>(T? Value, bool NotFound, string? Error)
    where T : class;

/// <summary><see cref="StaleLatest{T}"/> 的建立方法。</summary>
public static class StaleLatest
{
    /// <summary>把 API 的讀取結果轉成 <see cref="StaleLatest{T}"/>（成功時以 <paramref name="map"/> 轉成表單用的模型）。</summary>
    public static StaleLatest<T> From<TDto, T>(ApiResult<TDto> result, Func<TDto, T> map)
        where T : class
        => result.Success && result.Data is { } data
            ? new StaleLatest<T>(map(data), false, null)
            : new StaleLatest<T>(null, result.StatusCode == 404, result.UserMessage());
}
