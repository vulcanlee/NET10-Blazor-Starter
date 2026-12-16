using Microsoft.AspNetCore.Components;

namespace MyProject.Web.Client.Commons;

/// <summary>編輯窗標題列的說明鈕（0.10.72 起，可用性報告 S5），標記見 DialogHelpButton.razor。</summary>
public partial class DialogHelpButton
{
    private const string TipText = "這個視窗怎麼填？";

    [Inject]
    private PageHelpLauncher Launcher { get; set; } = default!;

    /// <summary>說明第三段裡的小節標題（不含 <c>### </c>），例如「新增／修改分類視窗」。</summary>
    [Parameter, EditorRequired]
    public string Section { get; set; } = string.Empty;

    /// <summary>
    /// 編輯窗的標題：標題文字後面接說明鈕。用法 <c>&lt;Modal TitleTemplate="@DialogHelpButton.Title(modalTitle, "新增／修改分類視窗")" …&gt;</c>，
    /// 一行就好，不必把整個視窗內容包進 <c>&lt;ChildContent&gt;</c>。
    /// </summary>
    public static RenderFragment Title(string? title, string section) => builder =>
    {
        builder.OpenElement(0, "span");
        builder.AddAttribute(1, "class", "dialog-title-text");
        builder.AddContent(2, title);
        builder.CloseElement();
        builder.OpenComponent<DialogHelpButton>(3);
        builder.AddComponentParameter(4, nameof(Section), section);
        builder.CloseComponent();
    };

    private Task OpenAsync() => Launcher.OpenAsync(Section);
}
