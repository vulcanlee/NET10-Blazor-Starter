using Microsoft.AspNetCore.Components;

namespace MyProject.Web.Client.Commons;

/// <summary>
/// 清單頁第一次讀資料的佔位（0.10.60 起，使用者 2026/12/11 決定）。表格寫法（<c>LoadingExperienceConventionTests</c> 守門）：
/// <code>
/// &lt;Table … Loading="@(isLoading &amp;&amp; hasLoaded)" EmptyTemplate="@LoadingPlaceholders.TableFirstLoad(hasLoaded)"&gt;
/// </code>
/// 還沒讀過（<c>hasLoaded</c> 是 false）：表頭照常出現，資料區超過 200 毫秒才顯示骨架列，不轉圈；
/// 讀過之後回傳 <c>null</c>，沒有資料時是表格原本的「沒有資料」，重新查詢用表格自己的 Loading（不會整表閃掉）。
/// <c>hasLoaded</c> 在第一次 <c>ReloadAsync</c> 結束時（成功或失敗都算）設為 true。
/// </summary>
public static class LoadingPlaceholders
{
    private static readonly RenderFragment TableSkeletonFragment = builder =>
    {
        builder.OpenComponent<DelayedContent>(0);
        builder.AddComponentParameter(1, nameof(DelayedContent.ChildContent), (RenderFragment)(inner =>
        {
            inner.OpenComponent<TableSkeleton>(0);
            inner.CloseComponent();
        }));
        builder.CloseComponent();
    };

    /// <summary>表格的 EmptyTemplate：還沒讀過回骨架，讀過回 <c>null</c>（用表格預設的空白樣式）。</summary>
    public static RenderFragment? TableFirstLoad(bool hasLoaded) => hasLoaded ? null : TableSkeletonFragment;

    /// <summary>頁面內任意區塊的第一次讀取（例如儀表板卡片、明細窗）：延遲顯示的表格骨架。</summary>
    public static RenderFragment Block => TableSkeletonFragment;
}
