using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;

namespace MyProject.Web.Client.Layout;

/// <summary>WASM 外框側邊欄（展開狀態）的一個選單節點，標記與 Server 版 <c>SidebarMenuNode</c> 相同（0.10.1 起）。</summary>
public partial class ClientSidebarMenuNode : ComponentBase
{
    [Parameter, EditorRequired]
    public ClientMenuItem Item { get; set; } = default!;

    [Parameter]
    public int Level { get; set; }

    [Parameter, EditorRequired]
    public string ItemKey { get; set; } = default!;


    private string GetMenuKey() => ItemKey;

    private NavLinkMatch GetMatchMode()
        => string.Equals(Item.Url, "/", StringComparison.Ordinal) ? NavLinkMatch.All : NavLinkMatch.Prefix;

    private string GetMaterialIconKind() => Item.IconKind;
}
