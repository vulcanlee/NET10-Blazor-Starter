using System.Text.RegularExpressions;

namespace MyProject.Tests.Client;

/// <summary>
/// 畫面用一般用語（0.10.73 起，可用性報告 S3，使用者 2026/12/16 決定：管理員以一般行政人員為主）：
/// 中文為主、原文為輔。畫面上的文字（標籤之間的文字與 Title／Label／Placeholder／Text 屬性）不直接出現技術字；
/// 需要對照原文時放在全形括號裡，例如「費率設定（AiPricingSettings）」「錯誤（ERROR）」；排程時間經 <c>CronText</c>、
/// 日誌等級經 <c>LogLevelRankHelper.ToDisplayText</c>、執行環境與呼叫類型經 <c>PlainTerms</c>。
/// </summary>
public sealed class PlainLanguageConventionTests
{
    /// <summary>不可直接出現在畫面上的技術字（全形括號裡的原文不算）。</summary>
    private static readonly (string Name, Regex Pattern)[] ForbiddenTerms =
    [
        ("Welcome", new Regex(@"(?<![A-Za-z])Welcome(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("cron 原文", new Regex(@"\*\s+\*\s+\*|\*/\d")),
        ("nlog.config", new Regex(@"nlog\.config", RegexOptions.IgnoreCase)),
        ("minlevel", new Regex(@"(?<![A-Za-z])minlevel(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("checkpoint", new Regex(@"(?<![A-Za-z])checkpoint(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("dbstat", new Regex(@"(?<![A-Za-z])dbstat(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("Prompt", new Regex(@"(?<![A-Za-z])prompts?(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("Response", new Regex(@"(?<![A-Za-z])responses?(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("completion", new Regex(@"(?<![A-Za-z])completion(?![A-Za-z])", RegexOptions.IgnoreCase)),
        ("設定鍵名", new Regex(@"(?<![A-Za-z])[A-Z][A-Za-z]*Settings(?![A-Za-z])|(?<![A-Za-z])appsettings(?![A-Za-z])")),
    ];

    private static readonly Regex TextNodePattern = new(@">(?<text>[^<>]+)<", RegexOptions.Compiled);

    private static readonly Regex TextAttributePattern = new(
        @"\b(?:Title|Label|Placeholder|Text|Tab)=""(?<text>[^""]*)""", RegexOptions.Compiled);

    private static readonly Regex FullWidthParentheses = new(@"（[^（）]*）", RegexOptions.Compiled);

    [Fact]
    public void ScreenText_ShouldNotShowTechnicalTermsOutsideParentheses()
    {
        var problems = new List<string>();
        var files = ScreenFiles();
        foreach (var path in files)
        {
            foreach (var text in VisibleTexts(File.ReadAllText(path)))
            {
                problems.AddRange(Find(text).Select(term => $"{Path.GetFileName(path)}：「{text.Trim()}」出現「{term}」"));
            }
        }

        Assert.True(problems.Count == 0, "畫面要用一般用語（原文放在全形括號裡）：" + Environment.NewLine + string.Join(Environment.NewLine, problems));
        // 防空跑：Views 與 Layout 底下的頁面。
        Assert.True(files.Count >= 50, $"只掃到 {files.Count} 個檔案，掃描範圍可能錯了");
    }

    [Theory]
    [InlineData("<p class=\"home-eyebrow\">Welcome</p>", "Welcome")]
    [InlineData("<code>@context.Cron</code><span>0 3 * * *</span>", "cron 原文")]
    [InlineData("<span>來自 nlog.config 的設定</span>", "nlog.config")]
    [InlineData("<span>目前無此檔案（已 checkpoint）</span><p>它是尚未 checkpoint 的交易</p>", "checkpoint")]
    [InlineData("<p>實際送出的 Prompt</p>", "Prompt")]
    [InlineData("<ToolbarIconButton Title=\"查看送出的 Prompt 與取得的 Response\" />", "Response")]
    [InlineData("<span>輸出（接收）completion</span>", "completion")]
    [InlineData("<div>請在 EmailSettings 將 Provider 設為 Smtp。</div>", "設定鍵名")]
    public void TheDetector_ShouldCatchTheOldWording(string markup, string expectedTerm)
    {
        var found = VisibleTexts(markup).SelectMany(Find).ToList();

        Assert.Contains(expectedTerm, found);
    }

    [Theory]
    [InlineData("<span>費率設定（AiPricingSettings）</span>")]
    [InlineData("<span>日誌設定檔（nlog.config）</span>")]
    [InlineData("<SafeTooltip Title=\"@context.Cron\"><span>@CronText.Describe(context.Cron)</span></SafeTooltip>")]
    [InlineData("@* 舊的寫法是 <span>Welcome</span> *@<span>系統版本</span>")]
    [InlineData("<div>\n    @{\n        var id = $\"prompt-nav-group-{index}\";\n    }\n</div>")]
    public void TheDetector_ShouldAllowOriginalTermsInParenthesesAndComments(string markup)
    {
        Assert.Empty(VisibleTexts(markup).SelectMany(Find));
    }

    private static IReadOnlyList<string> ScreenFiles()
        => SourceTree.UiFiles("*.razor")
            .Where(path => Path.GetRelativePath(SourceTree.Client, path).Split(Path.DirectorySeparatorChar)[0] is "Views" or "Layout")
            .ToList();

    /// <summary>畫面上的文字：拿掉 Razor 註解與 @code 區塊後，標籤之間的文字與顯示用的屬性值。</summary>
    private static IEnumerable<string> VisibleTexts(string markup)
    {
        var withoutComments = Regex.Replace(markup, @"@\*.*?\*@", string.Empty, RegexOptions.Singleline);
        var codeBlock = withoutComments.IndexOf("@code", StringComparison.Ordinal);
        var screen = codeBlock < 0 ? withoutComments : withoutComments[..codeBlock];
        // 標籤之間夾著 C#（@foreach、@{ … }）時那段不是畫面文字：含大括號的略過。
        return TextNodePattern.Matches(screen).Select(x => x.Groups["text"].Value)
            .Where(x => x.IndexOfAny(['{', '}']) < 0)
            .Concat(TextAttributePattern.Matches(screen).Select(x => x.Groups["text"].Value))
            .Where(x => !string.IsNullOrWhiteSpace(x));
    }

    private static IEnumerable<string> Find(string text)
    {
        var outsideParentheses = FullWidthParentheses.Replace(text, string.Empty);
        return ForbiddenTerms.Where(x => x.Pattern.IsMatch(outsideParentheses)).Select(x => x.Name);
    }
}
