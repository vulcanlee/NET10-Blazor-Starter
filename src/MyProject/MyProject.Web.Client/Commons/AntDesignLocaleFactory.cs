using AntDesign;
using AntDesign.Locales;

namespace MyProject.Web.Localization
{
    public static class AntDesignLocaleFactory
    {
        public static Locale Create(string cultureName)
        {
            var locale = LocaleProvider.GetLocale(cultureName);

            if (string.Equals(cultureName, "zh-TW", StringComparison.OrdinalIgnoreCase))
            {
                ApplyTraditionalChineseOverrides(locale);
            }

            return locale;
        }

        private static void ApplyTraditionalChineseOverrides(Locale locale)
        {
            locale.Table.TriggerAsc = "按一下依遞增排序";
            locale.Table.TriggerDesc = "按一下依遞減排序";
            locale.Table.CancelSort = "按一下取消排序";
            locale.Table.SortTitle = "排序";
            locale.Table.SelectionAll = "選取全部資料";
            locale.Table.Expand = "展開資料列";
            locale.Table.Collapse = "收合資料列";

            // 空狀態一律「目前沒有＿」（0.10.69 起，可用性報告 S1），表格與下拉清單的空白（AntDesign 的 Empty）也照這個句型。
            locale.Empty.Description = "目前沒有資料";
        }
    }
}
