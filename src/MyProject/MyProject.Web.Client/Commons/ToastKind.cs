namespace MyProject.Web.Components.Commons;

/// <summary>右下角會自動消失的提示卡種類（<see cref="ToastHost"/>，0.10.62 起）。</summary>
public enum ToastKind
{
    /// <summary>操作成功：綠色打勾（<see cref="ViewNotification.Success"/>）。</summary>
    Success,

    /// <summary>資訊：藍色（<see cref="ViewNotification.Info"/>）。</summary>
    Info,

    /// <summary>短暫的提醒：橘色（<see cref="ViewNotification.Warning"/>）。</summary>
    Warning,
}
