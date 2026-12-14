using AntDesign;
using Microsoft.AspNetCore.Components;

namespace MyProject.Web.Components.Commons;

/// <summary>
/// 小型確認窗的唯一入口。
///
/// 為什麼要收斂：各檢視自己寫 <c>ConfirmAsync</c> 時，該帶的參數必定會漏。
/// 0.9.25 之前就出現過 —— 例外紀錄與 Token 用量的六個「刪除／清空」全都少了
/// <c>OkButtonProps.Danger</c> 與 <c>MaskClosable = false</c>：長得像一般提醒，
/// 而且**誤點遮罩就直接執行了破壞性動作**。這種漏法不會壞、不會紅，只有使用者踩到才知道。
///
/// 視覺上也只能靠這裡分辨輕重：AntDesign 的 Confirm 會把 <c>ConfirmOptions.ClassName</c>
/// 無條件覆寫掉，個別確認窗無法掛自訂 class，所以「破壞性要長得不一樣」是靠
/// <c>OkButtonProps.Danger</c> 產生的 <c>.ant-btn-dangerous</c> 當 CSS hook
/// （見 <c>OverlayStyles.razor</c> 的 <c>.ant-modal-confirm:has(.ant-btn-dangerous)</c>）。
/// 少設一次 Danger，那個窗就不會轉紅調。
///
/// 具體文案仍由呼叫端提供 ——「清除 30 天未再發生的紀錄」這種訊息有資訊價值，
/// 不該為了收斂而被壓成罐頭句子。樣板只負責統一參數與按鈕行為。
///
/// 確認強度分三級，跟後果成正比（0.10.67 起，可用性報告 P4）：
/// 一般 <see cref="AskAsync"/>（可復原或只是提醒）、危險 <see cref="AskDestructiveAsync"/>（紅色，例如強制登出、刪除單筆日誌）、
/// 不可復原 <see cref="AskIrreversibleAsync"/>（紅色＋要打字才能按：永久刪除打那一筆的名稱，清空全部、依日期批次清除、
/// 資料保留的清理打「確認」）。否則使用者會養成「看到確認窗就按確定」的習慣。IrreversibleConfirmConventionTests 守門。
/// </summary>
public static class ConfirmDialog
{
    /// <summary>清空與清理類動作要打的字；與系統管理助理核准不可復原動作的字相同。</summary>
    public const string ConfirmWord = MyProject.Dtos.Ai.AgentConversationLimits.ConfirmText;

    /// <summary>
    /// 確認窗必須疊在表單對話窗之上。
    /// 0.9.25 起表單窗在等待確認期間會維持開啟（見 <see cref="FormModalFlow"/>），
    /// 沿用預設的 1000 就只剩 DOM 先後可以決定疊放順序。
    /// </summary>
    internal const int AboveFormModal = 1100;

    /// <summary>
    /// 破壞性動作（刪除、清空、放棄變更）的確認。
    /// 一律 <c>Danger</c> ＋ <c>MaskClosable = false</c>：誤點遮罩不該執行不可復原的動作。
    /// 回傳 true 表示使用者確認執行。
    /// </summary>
    public static Task<bool> AskDestructiveAsync(
        ModalService modalService,
        string title,
        string content,
        string okText,
        string cancelText = "取消")
    {
        return modalService.ConfirmAsync(new ConfirmOptions
        {
            Title = title,
            Content = content,
            OkText = okText,
            CancelText = cancelText,
            OkButtonProps = new ButtonProps { Danger = true },
            MaskClosable = false,
            ZIndex = AboveFormModal,
        });
    }

    /// <summary>
    /// 做了就無法復原的動作的確認（0.10.67 起）：紅色、點遮罩不關，內文下方要打出 <paramref name="requiredText"/>
    /// （<see cref="TypedConfirmField"/>）才能按「確定」。永久刪除單筆傳那一筆的名稱（帳號），其他傳 <see cref="ConfirmWord"/>。
    /// 回傳 true 表示使用者打對字並確認執行。
    /// </summary>
    public static async Task<bool> AskIrreversibleAsync(
        ModalService modalService,
        string title,
        string content,
        string okText,
        string requiredText,
        string cancelText = "取消")
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        ConfirmRef? confirmRef = null;
        var matched = false;

        async Task OnMatchChanged(bool now)
        {
            matched = now;
            if (confirmRef is not null)
            {
                confirmRef.Config.OkButtonProps.Disabled = !now;
                await confirmRef.UpdateConfigAsync();
            }
        }

        var options = new ConfirmOptions
        {
            Title = title,
            Content = (RenderFragment)(builder =>
            {
                builder.AddContent(0, content);
                builder.OpenComponent<TypedConfirmField>(1);
                builder.AddComponentParameter(2, nameof(TypedConfirmField.RequiredText), requiredText);
                builder.AddComponentParameter(3, nameof(TypedConfirmField.OnMatchChanged), (Func<bool, Task>)OnMatchChanged);
                builder.CloseComponent();
            }),
            OkText = okText,
            CancelText = cancelText,
            OkButtonProps = new ButtonProps { Danger = true, Disabled = true },
            MaskClosable = false,
            ZIndex = AboveFormModal,
            // 保險：萬一按鈕狀態沒有更新到畫面上，字沒打對時按「確定」也不關窗、不執行。
            OnOk = args =>
            {
                if (!matched)
                {
                    args.Cancel = true;
                    return Task.CompletedTask;
                }

                decision.TrySetResult(true);
                return Task.CompletedTask;
            },
            OnCancel = _ =>
            {
                decision.TrySetResult(false);
                return Task.CompletedTask;
            },
        };

        // 用 CreateConfirm（立即回傳 ConfirmRef）而不是 CreateConfirmAsync（要等確認窗關掉才回傳）：
        // 打字時要拿 ConfirmRef 更新「確定」按鈕的停用狀態；結果由 OnOk／OnCancel 交給 decision。
        confirmRef = modalService.CreateConfirm(options);
        return await decision.Task;
    }

    /// <summary>打的字是否與要求的相同（頭尾空白不算、大小寫要相同）。</summary>
    public static bool Matches(string? typed, string requiredText)
        => !string.IsNullOrWhiteSpace(requiredText)
            && string.Equals(typed?.Trim(), requiredText.Trim(), StringComparison.Ordinal);

    /// <summary>
    /// 非破壞性的確認與提醒（要不要這樣儲存、要不要套用某個設定）。
    /// 刻意不加 <c>Danger</c>：把每個提醒都染紅，紅色就不再代表任何事。
    /// 回傳 true 表示使用者選擇繼續。
    /// </summary>
    public static Task<bool> AskAsync(
        ModalService modalService,
        string title,
        string content,
        string okText,
        string cancelText = "取消")
    {
        return modalService.ConfirmAsync(new ConfirmOptions
        {
            Title = title,
            Content = content,
            OkText = okText,
            CancelText = cancelText,
            MaskClosable = false,
            ZIndex = AboveFormModal,
        });
    }

    /// <summary>
    /// 軟刪除的「刪除這一筆」確認（0.9.94 起：專案、分類、團隊）。資料可以還原，所以不用破壞性的紅色樣式，
    /// 但仍維持 <c>MaskClosable = false</c>，並明確告訴使用者去哪裡還原。
    /// </summary>
    public static Task<bool> AskSoftDeleteRecordAsync(ModalService modalService, string name)
        => AskAsync(
            modalService,
            "確認刪除",
            $"確定要刪除「{name}」嗎？刪除後可在工具列的「顯示已刪除」中還原。",
            "刪除");
}
