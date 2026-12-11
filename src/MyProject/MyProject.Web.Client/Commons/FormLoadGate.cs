namespace MyProject.Web.Client.Commons;

/// <summary>
/// 對話窗「先開窗、再讀資料」的狀態（0.10.60 起，使用者 2026/12/11 決定）。
///
/// 開窗方法的寫法（<c>FormOptionsConventionTests</c> 守門）：
/// <code>
/// var load = formLoad.Begin();
/// modalTitle = "新增…";
/// modalVisible = true;                 // 先開窗，窗內顯示 FormSkeleton（FormLoading）
/// await LoadFormOptionsAsync();        // 開窗時重讀選項：仍是第一個 await
/// …讀這一筆、填 CurrentRecord…（失敗：formLoad.Cancel(); modalVisible = false; 照舊提示）
/// if (!formLoad.IsCurrent(load)) return;   // 讀的期間使用者已關窗或又開了另一筆
/// dirtyTracker.Capture(CurrentRecord);
/// formLoad.Complete(load);
/// </code>
/// 取消鈕在讀取中直接關窗（<see cref="Cancel"/>），不問「要放棄修改嗎」；「儲存」在讀取中停用。
/// </summary>
public sealed class FormLoadGate
{
    private int version;

    /// <summary>窗已開、資料還沒讀完。</summary>
    public bool IsLoading { get; private set; }

    /// <summary>開始一次讀取，回傳這次的序號。</summary>
    public int Begin()
    {
        IsLoading = true;
        return ++version;
    }

    /// <summary>這次讀取還是最新的一次（期間沒有關窗或重開）。</summary>
    public bool IsCurrent(int load) => load == version && IsLoading;

    /// <summary>讀完：只有最新的一次會把狀態改成讀完。</summary>
    public void Complete(int load)
    {
        if (load == version)
        {
            IsLoading = false;
        }
    }

    /// <summary>放棄進行中的讀取（關窗或讀取失敗）：之後回來的結果一律丟掉。</summary>
    public void Cancel()
    {
        version++;
        IsLoading = false;
    }
}
