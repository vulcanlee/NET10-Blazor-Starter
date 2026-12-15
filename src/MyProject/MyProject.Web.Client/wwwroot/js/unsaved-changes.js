// 有未儲存的變更時，關分頁、重新整理、打別的網址前跳瀏覽器原生的「確定要離開嗎？」（0.10.68 起，可用性報告 P2）。
// 站內換頁（返回鍵、側邊選單）由 .NET 的 UnsavedChanges 以 Blazor 的換頁攔截處理，不經過這裡。
// beforeunload 當下同步問 .NET（只有 WebAssembly 能同步呼叫）：真的有變更才出提示。提示文字由瀏覽器決定，無法自訂。
// 被系統強制換頁（登入過期、強制登出）前 .NET 已呼叫 AllowLeave，HasUnsavedChanges 會回 false，不會卡住使用者。
(() => {
    let owner = null;

    // 還沒離開欄位就換頁（打完字直接按返回鍵、滑鼠側鍵、Alt+←）：AntDesign 的輸入框在 change（離開欄位）時才寫回模型，
    // 這時 .NET 看到的還是舊值、以為沒有變更。先替目前所在的欄位補送一次 change，讓打到一半的內容寫回去再判斷。
    const commitInput = () => {
        const el = document.activeElement;
        if (el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA')) {
            el.dispatchEvent(new Event('change', { bubbles: true }));
        }
    };

    window.appUnsavedChanges = {
        watch: (dotNetRef) => {
            owner = dotNetRef;
        },
        commitInput,
    };

    window.addEventListener('beforeunload', (event) => {
        if (!owner) {
            return;
        }

        let dirty = false;
        try {
            commitInput();
            dirty = owner.invokeMethod('HasUnsavedChanges') === true;
        } catch {
            // .NET 已經停止（例如程式出錯）：不攔，免得使用者關不掉分頁。
            dirty = false;
        }

        if (dirty) {
            event.preventDefault();
            event.returnValue = '';
        }
    });
})();
