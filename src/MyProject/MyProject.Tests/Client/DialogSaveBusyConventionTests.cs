using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 對話窗送出時看得到「處理中」（0.10.65 起，可用性報告 P1）：<c>Views</c> 下凡是有 <c>OnOk=</c> 的 <c>&lt;Modal&gt;</c>，
/// 都要有 <c>ConfirmLoading=</c>（多半綁 <c>FormSaveFeedback.IsSaving</c>），送出期間「儲存」轉圈、不能再按。
/// 純檢視的對話窗沒有 OnOk，不受影響；按下去不會送出請求的列入 <see cref="ModalsWithoutRequest"/> 並寫原因。
/// </summary>
public sealed class DialogSaveBusyConventionTests
{
    /// <summary>OK 按鈕不送出請求的對話窗（檔名＋標題片段）與原因。</summary>
    private static readonly Dictionary<string, string> ModalsWithoutRequest = new(StringComparer.Ordinal)
    {
        ["MyUserView.razor|已建立使用者"] = "「複製」只把登入資訊放進剪貼簿，不送出請求。",
    };

    [Fact]
    public void EveryModalWithOk_ShouldShowSavingState()
    {
        var checkedCount = 0;
        var missing = new List<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor", SearchOption.AllDirectories))
        {
            var name = Path.GetFileName(path);
            // 開始標籤到結尾的「">」換行為止（屬性值裡的 => 前面不是引號，不會被誤判成結尾）。
            foreach (Match tag in Regex.Matches(File.ReadAllText(path), @"<Modal\b.*?""\s*>\r?\n", RegexOptions.Singleline))
            {
                if (!tag.Value.Contains("OnOk=", StringComparison.Ordinal))
                {
                    continue;
                }

                checkedCount++;
                if (ModalsWithoutRequest.Keys.Any(key => key.StartsWith(name + "|", StringComparison.Ordinal)
                        && tag.Value.Contains(key[(name.Length + 1)..], StringComparison.Ordinal)))
                {
                    continue;
                }

                if (!tag.Value.Contains("ConfirmLoading=", StringComparison.Ordinal))
                {
                    var title = Regex.Match(tag.Value, @"Title=""([^\r\n]*?)""\s*\r?\n").Groups[1].Value;
                    missing.Add($"{name}（{title}）");
                }
            }
        }

        Assert.True(checkedCount >= 10, $"只找到 {checkedCount} 個有 OnOk 的對話窗，比對規則可能失效");
        Assert.True(missing.Count == 0,
            "這些對話窗按下確定後沒有「處理中」（請加 ConfirmLoading，見 FormSaveFeedback）：" + string.Join("、", missing));
    }

    /// <summary>
    /// 存檔成功直接關窗、清單在背景重讀（<c>_ = ReloadAsync()</c>，不等待）時，沒有事件替重讀的結果重畫，
    /// 所以 <c>ReloadAsync</c> 自己要呼叫 <c>StateHasChanged</c>；否則清單停在舊資料、剛存的那一列不會淡綠
    /// （0.10.65 實機發現：公告、AI 提示詞存檔後清單沒更新）。
    /// </summary>
    [Fact]
    public void BackgroundReload_ShouldRedrawWhenDone()
    {
        var checkedCount = 0;
        var missing = new List<string>();
        foreach (var path in Directory.GetFiles(Path.Combine(SourceTree.Client, "Views"), "*.razor.cs", SearchOption.AllDirectories))
        {
            var source = File.ReadAllText(path);
            if (!source.Contains("_ = ReloadAsync(", StringComparison.Ordinal))
            {
                continue;
            }

            checkedCount++;
            // 方法本體：宣告那一行的縮排，到同樣縮排的「}」為止。
            var body = Regex.Match(source, @"^(?<indent>[ ]*)(?:public|private)[^\r\n]*Task(?:<bool>)? ReloadAsync\([^\r\n]*\r?\n.*?^\k<indent>\}", RegexOptions.Singleline | RegexOptions.Multiline);
            if (!body.Success || !body.Value.Contains("StateHasChanged()", StringComparison.Ordinal))
            {
                missing.Add(Path.GetFileName(path));
            }
        }

        Assert.True(checkedCount >= 5, $"只找到 {checkedCount} 個在背景重讀的頁面，比對規則可能失效");
        Assert.True(missing.Count == 0,
            "這些頁面在背景重讀（_ = ReloadAsync()），但 ReloadAsync 讀完沒有自己重畫（請在讀完後呼叫 StateHasChanged）：" + string.Join("、", missing));
    }
}
