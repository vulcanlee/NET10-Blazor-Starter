namespace MyProject.Web.Components.Commons;

/// <summary>「更多」選單裡的一個動作（0.10.75 起，見 <c>RowMoreActions</c>）。</summary>
/// <param name="Title">選單文字，用語同列上的按鈕（例如「解鎖」「刪除」）。</param>
/// <param name="Icon">Material 圖示名稱，與放在列上時相同。</param>
/// <param name="OnClick">按下後要做的事；需要確認的動作自己先問（與列上的按鈕相同）。</param>
/// <param name="Show">這一列能不能做；false 的不列出。</param>
/// <param name="Danger">刪除這類動作用紅字。</param>
public sealed record RowMoreAction(string Title, string Icon, Func<Task> OnClick, bool Show = true, bool Danger = false);
