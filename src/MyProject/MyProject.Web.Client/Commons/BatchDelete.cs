using System.Text;
using AntDesign;
using MyProject.Models.Systems;

namespace MyProject.Web.Components.Commons;

/// <summary>批次刪除中沒有刪掉的一筆：畫面上的名稱與原因。</summary>
public sealed record BatchDeleteFailure(string Label, string Reason);

/// <summary>
/// 批次刪除的結果。<see cref="FirstException"/> 不為 null 表示途中有未預期的例外（已逐筆記錄）。
/// <see cref="Remaining"/>（0.10.70 起）：按了「停止」而沒有做的筆數；<see cref="DeletedPositions"/>：刪掉的那幾筆在原清單的位置（給「復原」用，見 <see cref="DeletedFrom"/>）。
/// </summary>
public sealed record BatchDeleteOutcome(int Succeeded, IReadOnlyList<BatchDeleteFailure> Failures, Exception? FirstException)
{
    public int Remaining { get; init; }

    public IReadOnlyList<int> DeletedPositions { get; init; } = [];

    /// <summary>從交給 <see cref="BatchDelete.RunAsync"/> 的同一份清單取出真的刪掉的那幾筆。</summary>
    public IReadOnlyList<T> DeletedFrom<T>(IReadOnlyList<T> items) => DeletedPositions.Select(position => items[position]).ToList();
}

/// <summary>
/// 批次刪除的進度與「停止」（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定）：頁面持有一個實例傳給
/// <see cref="BatchDeleteButton"/>（顯示「刪除中 n／N」與「停止」）與 <see cref="BatchDelete.RunAsync"/>（每刪完一筆前進一格）。
/// 按「停止」後做完當下那一筆就不再繼續，已刪的保留。從 <see cref="BatchDelete.RunAsync"/> 開始算執行中，到頁面在 finally 呼叫 <see cref="Finish"/>
/// （彙整通知、重讀清單之後）為止，這段期間按鈕不能再按。
/// </summary>
public sealed class BatchDeleteProgress
{
    public int Total { get; private set; }

    public int Done { get; private set; }

    public bool IsRunning { get; private set; }

    public bool IsStopRequested { get; private set; }

    /// <summary>進度或狀態變了：<see cref="BatchDeleteButton"/> 訂閱後重畫自己，頁面不用另外 StateHasChanged。</summary>
    public event Action? Changed;

    /// <summary>要求停止：做完當下那一筆就不再繼續。沒有在執行時不做事。</summary>
    public void Stop()
    {
        if (IsRunning && !IsStopRequested)
        {
            IsStopRequested = true;
            Changed?.Invoke();
        }
    }

    /// <summary>整個批次（含通知與重讀清單）結束：頁面在 finally 呼叫。</summary>
    public void Finish()
    {
        IsRunning = false;
        IsStopRequested = false;
        Changed?.Invoke();
    }

    internal void Start(int total)
    {
        Total = total;
        Done = 0;
        IsRunning = true;
        IsStopRequested = false;
        Changed?.Invoke();
    }

    internal void Advance()
    {
        Done++;
        Changed?.Invoke();
    }
}

/// <summary>
/// 列表頁「刪除選取」的共用流程（0.9.132 起）：確認 → 逐筆呼叫該頁既有的單筆刪除 → 彙整通知。
///
/// 刻意逐筆呼叫單筆刪除、不另寫批次服務方法：每頁的刪除規則（團隊範圍、不能刪自己、預設角色…）
/// 與每筆一列的稽核紀錄都留在原處，批次不會變成繞過規則的另一條路。
/// 能刪的照刪、刪不掉的列出原因；某一筆丟例外也不中斷其他筆。
/// </summary>
public static class BatchDelete
{
    /// <summary>確認窗與結果通知最多列出幾筆名稱，其餘只給筆數。</summary>
    public const int MaxListed = 10;

    internal const string UnexpectedReason = "發生未預期的錯誤";

    /// <summary>
    /// 由深到淺排序（相同深度維持原順序）：樹狀資料先刪子再刪父，
    /// 同時勾了父與它底下全部的子時，父才不會因為「還有子項」被擋下。
    /// </summary>
    public static IReadOnlyList<T> DeepestFirst<T>(IEnumerable<T> items, Func<T, int> depthOf)
        => items.OrderByDescending(depthOf).ToList();

    /// <summary>
    /// 確認窗：列出筆數與名稱。<paramref name="restorable"/> 為 true（軟刪除）時用一般確認窗並提示去哪裡還原；
    /// 否則用破壞性（紅色）確認窗。<paramref name="note"/> 是額外說明（例如「原始明細檔也會一併移除」）。
    /// </summary>
    public static Task<bool> AskAsync(ModalService modalService, IReadOnlyList<string> labels, bool restorable, string? note = null)
    {
        var content = BuildConfirmContent(labels, restorable, note);
        return restorable
            ? ConfirmDialog.AskAsync(modalService, "確認刪除", content, "刪除")
            : ConfirmDialog.AskDestructiveAsync(modalService, "確認刪除", content, "刪除");
    }

    /// <summary>
    /// 依序刪除每一筆。<paramref name="keyOf"/> 只用於日誌（請給 Id 或檔名，不要給姓名）；
    /// <paramref name="labelOf"/> 是失敗清單上給使用者看的名稱。
    /// <paramref name="progress"/>（0.10.70 起，頁面一律要傳，<c>RecoveryConventionTests</c> 守門）：每刪完一筆前進一格；
    /// 按了「停止」就不再刪下一筆，沒做的筆數放在 <see cref="BatchDeleteOutcome.Remaining"/>。
    /// </summary>
    public static Task<BatchDeleteOutcome> RunAsync<T>(
        IReadOnlyList<T> items,
        Func<T, string> keyOf,
        Func<T, string> labelOf,
        Func<T, Task<VerifyRecordResult>> deleteOne,
        ILogger logger,
        BatchDeleteProgress? progress = null)
        => RunCoreAsync(items, keyOf, labelOf, deleteOne, logger, progress, restore: false);

    /// <summary>
    /// 逐筆執行（刪除或還原，0.10.71 起共用）。日誌樣板依動作分開寫成常數（結構化日誌的樣板不可組字串）。
    /// </summary>
    internal static async Task<BatchDeleteOutcome> RunCoreAsync<T>(
        IReadOnlyList<T> items,
        Func<T, string> keyOf,
        Func<T, string> labelOf,
        Func<T, Task<VerifyRecordResult>> runOne,
        ILogger logger,
        BatchDeleteProgress? progress,
        bool restore)
    {
        var succeeded = 0;
        var failures = new List<BatchDeleteFailure>();
        var deletedPositions = new List<int>();
        Exception? firstException = null;
        var processed = 0;
        progress?.Start(items.Count);

        for (var position = 0; position < items.Count; position++)
        {
            if (progress?.IsStopRequested == true)
            {
                break;
            }

            var item = items[position];
            processed++;
            try
            {
                var result = await runOne(item);
                if (result.Success)
                {
                    succeeded++;
                    deletedPositions.Add(position);
                    continue;
                }

                if (restore)
                {
                    logger.LogInformation("Batch restore item rejected. ItemKey={ItemKey}, Message={Message}", keyOf(item), result.Message);
                }
                else
                {
                    logger.LogInformation("Batch delete item rejected. ItemKey={ItemKey}, Message={Message}", keyOf(item), result.Message);
                }

                failures.Add(new BatchDeleteFailure(labelOf(item), result.Message));
            }
            catch (Exception ex)
            {
                if (restore)
                {
                    logger.LogError(ex, "Batch restore item failed. ItemKey={ItemKey}", keyOf(item));
                }
                else
                {
                    logger.LogError(ex, "Batch delete item failed. ItemKey={ItemKey}", keyOf(item));
                }

                firstException ??= ex;
                failures.Add(new BatchDeleteFailure(labelOf(item), UnexpectedReason));
            }
            finally
            {
                progress?.Advance();
            }
        }

        var remaining = items.Count - processed;
        if (restore)
        {
            logger.LogInformation("Batch restore completed. Requested={Requested}, Succeeded={Succeeded}, Failed={Failed}, Remaining={Remaining}",
                items.Count, succeeded, failures.Count, remaining);
        }
        else
        {
            logger.LogInformation("Batch delete completed. Requested={Requested}, Succeeded={Succeeded}, Failed={Failed}, Remaining={Remaining}",
                items.Count, succeeded, failures.Count, remaining);
        }

        return new BatchDeleteOutcome(succeeded, failures, firstException) { Remaining = remaining, DeletedPositions = deletedPositions };
    }

    /// <summary>
    /// 全部成功：一般成功通知；有 <paramref name="undo"/>（軟刪除的頁面，0.10.70 起）且有刪掉的時改用 <see cref="ViewNotification.Deleted"/>，卡上有「復原」。
    /// 有失敗：可複製、不自動關閉的錯誤通知並列出原因（不放「復原」：錯誤通知要使用者先看原因，刪掉的那幾筆仍可在「顯示已刪除」裡還原）；
    /// 途中有例外時改用 <see cref="ViewNotification.UnexpectedError"/>（附追蹤碼與例外詳細資料）。
    /// </summary>
    public static void Notify(NotificationService notificationService, BatchDeleteOutcome outcome, Func<Task>? undo = null)
    {
        var text = BuildResultText(outcome);
        if (outcome.Failures.Count == 0)
        {
            if (undo is not null && outcome.Succeeded > 0)
            {
                ViewNotification.Deleted(notificationService, text, undo);
            }
            else
            {
                ViewNotification.Success(notificationService, text);
            }
        }
        else if (outcome.FirstException is { } ex)
        {
            ViewNotification.UnexpectedError(notificationService, text, ex);
        }
        else
        {
            ViewNotification.Error(notificationService, text);
        }
    }

    internal static string BuildConfirmContent(IReadOnlyList<string> labels, bool restorable, string? note)
    {
        var sb = new StringBuilder();
        sb.Append("確定要刪除以下 ").Append(labels.Count).Append(" 筆紀錄嗎？");
        foreach (var label in labels.Take(MaxListed))
        {
            sb.Append('\n').Append("・").Append(label);
        }

        if (labels.Count > MaxListed)
        {
            sb.Append('\n').Append("…等共 ").Append(labels.Count).Append(" 筆");
        }

        sb.Append('\n');
        if (!string.IsNullOrWhiteSpace(note))
        {
            sb.Append('\n').Append(note);
        }

        sb.Append('\n').Append(restorable
            ? "刪除後可在工具列的「顯示已刪除」中還原。"
            : "此操作無法復原。");
        return sb.ToString();
    }

    /// <summary>結果文字；<paramref name="verb"/> 是「刪除」或「還原」（<see cref="BatchRestore"/>）。</summary>
    internal static string BuildResultText(BatchDeleteOutcome outcome, string verb = "刪除")
    {
        var stopped = outcome.Remaining > 0 ? $"其餘 {outcome.Remaining} 筆未{verb}（已停止）" : null;
        if (outcome.Failures.Count == 0)
        {
            return stopped is null ? $"已{verb} {outcome.Succeeded} 筆" : $"已{verb} {outcome.Succeeded} 筆，{stopped}";
        }

        var sb = new StringBuilder();
        sb.Append('已').Append(verb).Append(' ').Append(outcome.Succeeded).Append(" 筆，").Append(outcome.Failures.Count).Append(" 筆未").Append(verb).Append('：');
        foreach (var failure in outcome.Failures.Take(MaxListed))
        {
            sb.Append('\n').Append("・").Append(failure.Label).Append("：").Append(failure.Reason);
        }

        if (outcome.Failures.Count > MaxListed)
        {
            sb.Append('\n').Append("另有 ").Append(outcome.Failures.Count - MaxListed).Append(" 筆未列出");
        }

        if (stopped is not null)
        {
            sb.Append('\n').Append(stopped);
        }

        return sb.ToString();
    }
}

/// <summary>
/// 已刪除清單的「還原選取」（0.10.71 起，可用性報告 S2，使用者 2026/12/16 決定）：流程與 <see cref="BatchDelete"/> 相同 ——
/// 確認 → 逐筆呼叫該頁既有的單筆還原 API（規則與每筆一列的稽核留在原處）→ 「還原中 n／N」可停止 → 彙整通知。
/// 進度與按鈕共用 <see cref="BatchDeleteProgress"/> 與 <see cref="BatchDeleteButton"/>（<c>Restore="true"</c>）。
/// </summary>
public static class BatchRestore
{
    /// <summary>確認窗：列出筆數與名稱（還原不是破壞性動作，用一般確認窗）。</summary>
    public static Task<bool> AskAsync(ModalService modalService, IReadOnlyList<string> labels)
        => ConfirmDialog.AskAsync(modalService, "確認還原", BuildConfirmContent(labels), "還原");

    /// <summary>依序還原每一筆；參數同 <see cref="BatchDelete.RunAsync"/>（頁面一律要傳 <paramref name="progress"/>，<c>ListQueryStateConventionTests</c> 守門）。</summary>
    public static Task<BatchDeleteOutcome> RunAsync<T>(
        IReadOnlyList<T> items,
        Func<T, string> keyOf,
        Func<T, string> labelOf,
        Func<T, Task<VerifyRecordResult>> restoreOne,
        ILogger logger,
        BatchDeleteProgress? progress = null)
        => BatchDelete.RunCoreAsync(items, keyOf, labelOf, restoreOne, logger, progress, restore: true);

    /// <summary>全部成功：成功通知「已還原 N 筆」；有失敗：錯誤通知列出原因；途中有例外：<see cref="ViewNotification.UnexpectedError"/>。</summary>
    public static void Notify(NotificationService notificationService, BatchDeleteOutcome outcome)
    {
        var text = BatchDelete.BuildResultText(outcome, "還原");
        if (outcome.Failures.Count == 0)
        {
            ViewNotification.Success(notificationService, text);
        }
        else if (outcome.FirstException is { } ex)
        {
            ViewNotification.UnexpectedError(notificationService, text, ex);
        }
        else
        {
            ViewNotification.Error(notificationService, text);
        }
    }

    internal static string BuildConfirmContent(IReadOnlyList<string> labels)
    {
        var sb = new StringBuilder();
        sb.Append("確定要還原以下 ").Append(labels.Count).Append(" 筆紀錄嗎？");
        foreach (var label in labels.Take(BatchDelete.MaxListed))
        {
            sb.Append('\n').Append("・").Append(label);
        }

        if (labels.Count > BatchDelete.MaxListed)
        {
            sb.Append('\n').Append("…等共 ").Append(labels.Count).Append(" 筆");
        }

        return sb.ToString();
    }
}
