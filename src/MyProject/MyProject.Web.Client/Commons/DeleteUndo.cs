using AntDesign;
using MyProject.Models.Systems;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 刪除後提示卡上的「復原」（0.10.70 起，可用性報告 S6，使用者 2026/12/15 決定）：交給 <see cref="ViewNotification.Deleted"/> 的動作。
///
/// 與 <see cref="BatchDelete"/> 同一個原則：逐筆呼叫該頁既有的單筆還原 API（與「顯示已刪除」裡的「還原」同一條路），
/// 不另寫批次服務方法 —— 還原的規則與每筆一列的稽核紀錄都留在原處。按下不再確認（剛刪的就是使用者自己選的那幾筆）。
/// 全部還原：「已復原 N 筆」；有還原不了的：錯誤通知列出原因；最後一律重讀清單。
/// </summary>
public static class DeleteUndo
{
    /// <summary>
    /// 建立「復原」動作。<paramref name="keys"/> 是剛刪掉的那幾筆的 Id（日誌只記 Id）；<paramref name="restoreOne"/> 一般是該頁的 <c>Api.RestoreAsync</c>；
    /// <paramref name="reload"/> 是該頁重讀清單（提示卡換頁時會收起，所以按下時頁面一定還在）。
    /// </summary>
    public static Func<Task> For<TKey>(
        IReadOnlyList<TKey> keys,
        Func<TKey, Task<VerifyRecordResult>> restoreOne,
        Func<Task> reload,
        NotificationService notificationService,
        ILogger logger)
        => () => RestoreAsync(keys, restoreOne, reload, notificationService, logger);

    internal static async Task RestoreAsync<TKey>(
        IReadOnlyList<TKey> keys,
        Func<TKey, Task<VerifyRecordResult>> restoreOne,
        Func<Task> reload,
        NotificationService notificationService,
        ILogger logger)
    {
        logger.LogInformation("Undo delete requested. Count={Count}", keys.Count);
        try
        {
            var restored = 0;
            var reasons = new List<string>();
            foreach (var key in keys)
            {
                var result = await restoreOne(key);
                if (result.Success)
                {
                    restored++;
                    continue;
                }

                logger.LogInformation("Undo delete item rejected. ItemKey={ItemKey}, Message={Message}", key, result.Message);
                reasons.Add(result.Message);
            }

            logger.LogInformation("Undo delete completed. Requested={Requested}, Restored={Restored}", keys.Count, restored);
            if (reasons.Count == 0)
            {
                ViewNotification.Success(notificationService, $"已復原 {restored} 筆");
            }
            else
            {
                ViewNotification.Error(notificationService, BuildFailureText(restored, reasons));
            }

            await reload();
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled exception while undoing delete.");
            ViewNotification.UnexpectedError(notificationService, "復原時發生未預期的錯誤，請到「顯示已刪除」裡還原，或聯絡系統管理員。", ex);
        }
    }

    internal static string BuildFailureText(int restored, IReadOnlyList<string> reasons)
    {
        var lines = reasons.Distinct().Take(BatchDelete.MaxListed).Select(reason => $"・{reason}");
        return $"已復原 {restored} 筆，{reasons.Count} 筆無法復原：\n{string.Join('\n', lines)}";
    }
}
