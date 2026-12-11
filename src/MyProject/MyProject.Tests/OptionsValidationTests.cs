using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using MyProject.Models.Systems;
using MyProject.Web.Auth;
using MyProject.Web.Configuration;
using MyProject.Web.Configuration.Validation;
using MyProject.Web.Extensions;

namespace MyProject.Tests;

/// <summary>
/// 0.9.92 起每個設定類別都在啟動時驗證：設定矛盾、拼錯、格式錯誤一律拒絕啟動。
///
/// 每個反例都斷言錯誤訊息含**設定鍵**：訊息是給部署的人看的，看不出要改哪一行就等於沒有驗證。
/// </summary>
public sealed class OptionsValidationTests
{
    // ---------- SystemSettings ----------

    [Fact]
    public void SystemSettings_ValidPaths_ShouldPass()
        => AssertValid(new SystemSettingsValidator().Validate(null, ValidSystemSettings()));

    [Theory]
    [InlineData("")]
    [InlineData("DB")]
    [InlineData(@"..\DB")]
    public void SystemSettings_MissingOrRelativePath_ShouldFail(string path)
    {
        var settings = ValidSystemSettings();
        settings.ExternalFileSystem.DatabasePath = path;

        AssertInvalid(new SystemSettingsValidator().Validate(null, settings), "SystemSettings:ExternalFileSystem:DatabasePath");
    }

    [Fact]
    public void SystemSettings_ShouldReportEveryInvalidPathAtOnce()
    {
        var settings = ValidSystemSettings();
        settings.ExternalFileSystem.ExceptionPath = "";
        settings.ExternalFileSystem.AiCallLogPath = "logs";
        settings.SystemInformation.SystemName = " ";

        var result = new SystemSettingsValidator().Validate(null, settings);

        AssertInvalid(result, "ExceptionPath");
        AssertInvalid(result, "AiCallLogPath");
        AssertInvalid(result, "SystemInformation:SystemName");
    }

    // ---------- 相對於 DataRootPath 的路徑（0.10.59 起） ----------

    [Theory]
    [InlineData("DB", @"C:\temp\app\DB")]
    [InlineData(@"Data\Keys", @"C:\temp\app\Data\Keys")]
    [InlineData(@"..\Outside", @"C:\temp\Outside")]
    [InlineData(@"D:\backup\app", @"D:\backup\app")]
    [InlineData(@"\\fileserver\share\Keys", @"\\fileserver\share\Keys")]
    public void ResolveRelativePaths_ShouldCombineRelativePathsWithDataRoot(string value, string expected)
    {
        var settings = ValidSystemSettings();
        settings.ExternalFileSystem.DatabasePath = value;

        settings.ExternalFileSystem.ResolveRelativePaths();

        Assert.Equal(expected, settings.ExternalFileSystem.DatabasePath);
        Assert.Equal(@"C:\temp\app", settings.ExternalFileSystem.DataRootPath);
    }

    [Fact]
    public void ResolveRelativePaths_ShouldCoverEveryPathProperty()
    {
        // 以反射列舉：每個路徑屬性都寫相對值，換算後都要在根目錄底下（日後新增的路徑不必改換算程式）。
        var paths = new ExternalFileSystem { DataRootPath = @"C:\temp\app" };
        var pathProperties = typeof(ExternalFileSystem).GetProperties()
            .Where(p => p.PropertyType == typeof(string) && p.Name.EndsWith("Path", StringComparison.Ordinal) && p.Name != nameof(ExternalFileSystem.DataRootPath))
            .ToList();
        Assert.Equal(12, pathProperties.Count);
        pathProperties.ForEach(p => p.SetValue(paths, p.Name));

        paths.ResolveRelativePaths();

        Assert.All(pathProperties, p => Assert.Equal(@"C:\temp\app\" + p.Name, (string?)p.GetValue(paths)));
    }

    [Theory]
    [InlineData(@"\DB")]
    [InlineData("C:DB")]
    public void DriveRelativePath_ShouldNotBeResolved_AndShouldFailValidation(string value)
    {
        var settings = ValidSystemSettings();
        settings.ExternalFileSystem.DatabasePath = value;

        settings.ExternalFileSystem.ResolveRelativePaths();

        Assert.Equal(value, settings.ExternalFileSystem.DatabasePath);
        AssertInvalid(new SystemSettingsValidator().Validate(null, settings), "SystemSettings:ExternalFileSystem:DatabasePath");
    }

    [Fact]
    public void RelativePath_WithoutDataRoot_ShouldFailValidation_AndPointToDataRootPath()
    {
        var settings = ValidSystemSettings();
        settings.ExternalFileSystem.DataRootPath = "";
        settings.ExternalFileSystem.DatabasePath = "DB";

        settings.ExternalFileSystem.ResolveRelativePaths();
        var result = new SystemSettingsValidator().Validate(null, settings);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("SystemSettings:ExternalFileSystem:DatabasePath", StringComparison.Ordinal)
            && f.Contains("DataRootPath", StringComparison.Ordinal) && f.Contains("相對路徑", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ShippedConfiguration_ShouldResolveEveryDataFolderUnderTheDataRoot()
    {
        // 出貨的 appsettings.json 其他 12 個路徑都是相對路徑：正式環境只改 DataRootPath，Options 讀到的就是根目錄底下的完整路徑。
        var root = Path.Combine(Path.GetTempPath(), "relative-root-" + Guid.NewGuid().ToString("N"));
        var configuration = ShippedConfiguration()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["SystemSettings:ExternalFileSystem:DataRootPath"] = root })
            .Build();
        var services = new ServiceCollection();
        services.AddConfiguredOptions(configuration);
        using var provider = services.BuildServiceProvider();

        var paths = provider.GetRequiredService<IOptions<SystemSettings>>().Value.ExternalFileSystem;

        Assert.Equal(Path.Combine(root, "DB"), paths.DatabasePath);
        Assert.Equal(Path.Combine(root, "Backup"), paths.BackupPath);
        Assert.Equal(Path.Combine(root, "AuditKey"), paths.AuditKeyPath);
        await ValidateRegisteredOptions(ShippedConfiguration(), new() { ["SystemSettings:ExternalFileSystem:DataRootPath"] = root });
    }

    // ---------- BootstrapSettings ----------

    [Theory]
    [InlineData("", "secret", "BootstrapSettings:SupportAccount")]
    [InlineData("support", "", "BootstrapSettings:SupportPassword")]
    public void BootstrapSettings_BlankAccountOrPassword_ShouldFail(string account, string password, string key)
        => AssertInvalid(
            new BootstrapSettingsValidator().Validate(null, new BootstrapSettings { SupportAccount = account, SupportPassword = password }),
            key);

    // ---------- RateLimit ----------

    [Theory]
    [InlineData(0, 10, "RateLimit:ApiRequestsPerMinute")]
    [InlineData(120, -1, "RateLimit:LoginRequestsPerMinute")]
    public void RateLimit_NonPositive_ShouldFail(int api, int login, string key)
        => AssertInvalid(
            new RateLimitSettingsValidator().Validate(null, new RateLimitSettings { ApiRequestsPerMinute = api, LoginRequestsPerMinute = login }),
            key);

    // ---------- AiSettings ----------

    [Fact]
    public void AiSettings_ShippedDefaultWithoutApiKey_ShouldPass()
        => AssertValid(new AiSettingsValidator().Validate(null, new AiSettings()));

    [Fact]
    public void AiSettings_UnknownProvider_ShouldFail()
        => AssertInvalid(new AiSettingsValidator().Validate(null, new AiSettings { Provider = "Gemini" }), "AiSettings:Provider");

    [Fact]
    public void AiSettings_EndpointWithoutScheme_ShouldFail()
        => AssertInvalid(
            new AiSettingsValidator().Validate(null, new AiSettings { Endpoint = "myres.openai.azure.com" }),
            "AiSettings:Endpoint");

    [Fact]
    public void AiSettings_ApiKeyWithoutModelOrAzureEndpoint_ShouldFail()
    {
        var result = new AiSettingsValidator().Validate(null, new AiSettings { ApiKey = "key", Provider = "AzureOpenAI" });

        AssertInvalid(result, "AiSettings:Model");
        AssertInvalid(result, "AiSettings:Endpoint");
    }

    [Fact]
    public void AiSettings_CompleteOpenAiSettings_ShouldPass()
        => AssertValid(new AiSettingsValidator().Validate(null, new AiSettings { Provider = "openai", ApiKey = "key", Model = "gpt-6" }));

    [Theory]
    [InlineData(0, null, null, "AiSettings:TimeoutSeconds")]
    [InlineData(600, 0, null, "AiSettings:MaxOutputTokens")]
    [InlineData(600, null, 2.5, "AiSettings:Temperature")]
    public void AiSettings_OutOfRangeNumbers_ShouldFail(int timeoutSeconds, int? maxOutputTokens, double? temperature, string key)
        => AssertInvalid(
            new AiSettingsValidator().Validate(null, new AiSettings
            {
                TimeoutSeconds = timeoutSeconds,
                MaxOutputTokens = maxOutputTokens,
                Temperature = temperature,
            }),
            key);

    [Theory]
    [InlineData("extreme")]
    [InlineData("minimal")]
    [InlineData(" ")]
    public void AiSettings_UnknownAgentReasoningEffort_ShouldFail(string value)
        => AssertInvalid(
            new AiSettingsValidator().Validate(null, new AiSettings { AgentReasoningEffort = value }),
            "AiSettings:AgentReasoningEffort");

    [Theory]
    [InlineData(null)]
    [InlineData("none")]
    [InlineData("Low")]
    [InlineData("medium")]
    [InlineData("HIGH")]
    [InlineData("xhigh")]
    public void AiSettings_KnownAgentReasoningEffort_ShouldPass(string? value)
        => AssertValid(new AiSettingsValidator().Validate(null, new AiSettings { AgentReasoningEffort = value }));

    // ---------- AiPricingSettings ----------

    [Fact]
    public void AiPricing_NonPositiveExchangeRate_ShouldFail()
        => AssertInvalid(new AiPricingSettingsValidator().Validate(null, new AiPricingSettings { UsdToTwd = 0 }), "AiPricingSettings:UsdToTwd");

    [Fact]
    public void AiPricing_NegativeRateAndLongContextWithoutThreshold_ShouldFail()
    {
        var settings = new AiPricingSettings
        {
            UsdToTwd = 31.5,
            Models =
            {
                ["gpt-test"] = new AiModelPricing
                {
                    Rates = new AiModelRates { TextInputPerMillion = -1 },
                    LongContextRates = new AiModelRates { TextInputPerMillion = 2 },
                    LongContextThresholdTokens = 0,
                },
            },
        };

        var result = new AiPricingSettingsValidator().Validate(null, settings);

        AssertInvalid(result, "AiPricingSettings:Models:gpt-test:Rates:TextInputPerMillion");
        AssertInvalid(result, "AiPricingSettings:Models:gpt-test:LongContextThresholdTokens");
    }

    // ---------- CacheSettings ----------

    [Theory]
    [InlineData("Memcached", "", 30, "CacheSettings:Provider")]
    [InlineData("Redis", "", 30, "CacheSettings:RedisConnection")]
    [InlineData("Memory", "", 0, "CacheSettings:DefaultExpirationMinutes")]
    public void Cache_InvalidSettings_ShouldFail(string provider, string redis, int minutes, string key)
        => AssertInvalid(
            new CacheSettingsValidator().Validate(null, new CacheSettings { Provider = provider, RedisConnection = redis, DefaultExpirationMinutes = minutes }),
            key);

    // ---------- Cors ----------

    [Theory]
    [InlineData("*")]
    [InlineData("app.example.com")]
    [InlineData("https://app.example.com/")]
    [InlineData("https://app.example.com/path")]
    [InlineData("ftp://app.example.com")]
    public void Cors_InvalidOrigin_ShouldFail(string origin)
        => AssertInvalid(new CorsSettingsValidator().Validate(null, new CorsSettings { AllowedOrigins = [origin] }), "Cors:AllowedOrigins");

    [Fact]
    public void Cors_ValidOrigins_ShouldPass()
        => AssertValid(new CorsSettingsValidator().Validate(null, new CorsSettings
        {
            AllowedOrigins = ["https://app.example.com", "http://localhost:5173"],
        }));

    // ---------- GoogleOAuth ----------

    [Fact]
    public void GoogleOAuth_EnabledWithoutCredentials_ShouldFail()
    {
        var result = new GoogleOAuthSettingsValidator().Validate(null, new GoogleOAuthSettings { Enabled = true });

        AssertInvalid(result, "GoogleOAuthSettings:ClientId");
        AssertInvalid(result, "GoogleOAuthSettings:ClientSecret");
    }

    [Fact]
    public void GoogleOAuth_Disabled_ShouldPassEvenWhenEmpty()
        => AssertValid(new GoogleOAuthSettingsValidator().Validate(null, new GoogleOAuthSettings { Enabled = false }));

    // ---------- ForwardedHeaders ----------

    [Theory]
    [InlineData("10.0.0.0/40", "KnownNetworks")]
    [InlineData("10.0.0.0", "KnownNetworks")]
    [InlineData("not-an-ip/8", "KnownNetworks")]
    public void ForwardedHeaders_InvalidNetwork_ShouldFail(string network, string key)
        => AssertInvalid(
            new ForwardedHeadersSettingsValidator().Validate(null, new ForwardedHeadersSettings { KnownNetworks = [network] }),
            $"ForwardedHeaders:{key}");

    [Fact]
    public void ForwardedHeaders_InvalidProxy_ShouldFail()
        => AssertInvalid(
            new ForwardedHeadersSettingsValidator().Validate(null, new ForwardedHeadersSettings { KnownProxies = ["proxy.local"] }),
            "ForwardedHeaders:KnownProxies");

    [Fact]
    public void ForwardedHeaders_ValidEntries_ShouldPass()
        => AssertValid(new ForwardedHeadersSettingsValidator().Validate(null, new ForwardedHeadersSettings
        {
            KnownProxies = ["10.0.0.5", "::1"],
            KnownNetworks = ["10.0.0.0/8", "fd00::/64"],
        }));

    // ---------- 既有類別補上的缺口（透過實際註冊驗證） ----------

    [Fact]
    public async Task EmailPublicBaseUrl_WithoutScheme_ShouldFailOnStart()
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => ValidateRegisteredOptions(ShippedConfiguration(), new() { ["EmailSettings:PublicBaseUrl"] = "erp.example.com" }));

        Assert.Contains("EmailSettings:PublicBaseUrl", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ExceptionAlertRecipient_InvalidEmail_ShouldFailOnStart()
    {
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => ValidateRegisteredOptions(ShippedConfiguration(), new() { ["ExceptionAlertSettings:Recipients:0"] = "ops-team" }));

        Assert.Contains("ExceptionAlertSettings:Recipients", exception.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("36501")]
    public async Task SoftDeletePurgeAfterDays_OutOfRange_ShouldFailOnStart(string days)
    {
        // 保留天數寫壞時拒絕啟動：不可以讓自動永久刪除用錯的門檻刪資料（0.9.97 起）。
        var exception = await Assert.ThrowsAsync<OptionsValidationException>(
            () => ValidateRegisteredOptions(ShippedConfiguration(), new() { ["SoftDeleteSettings:PurgeAfterDays"] = days }));

        Assert.Contains("PurgeAfterDays", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TypeMismatch_InClassWithoutRules_ShouldFailOnStart()
    {
        // Security 沒有欄位規則；改用 ValidateOnStart 之後，bool 填錯在啟動時就失敗，而不是第一次讀取時。
        await Assert.ThrowsAnyAsync<Exception>(
            () => ValidateRegisteredOptions(ShippedConfiguration(), new() { ["Security:ReturnExceptionDetails"] = "yes" }));
    }

    // ---------- 範本出貨的設定 ----------

    [Theory]
    [InlineData(null)]
    [InlineData("Development")]
    [InlineData("Production")]
    public async Task ShippedAppSettings_ShouldPassValidation(string? environment)
    {
        // Production 範本刻意把機密留空，要由環境變數提供（StartupSafetyValidator 也會擋）；這裡模擬已提供的狀態。
        var overrides = environment == "Production"
            ? new Dictionary<string, string?> { ["BootstrapSettings:SupportPassword"] = "a-production-password" }
            : [];

        await ValidateRegisteredOptions(ShippedConfiguration(environment), overrides);
    }

    // ---------- 守門 ----------

    [Fact]
    public void ConfigurationSections_ShouldNeverBeBoundWithoutStartupValidation()
    {
        var webRoot = Path.Combine(FindSourceRoot(), "MyProject.Web");
        var files = new[] { Path.Combine(webRoot, "Program.cs") }
            .Concat(Directory.EnumerateFiles(Path.Combine(webRoot, "Extensions"), "*.cs"))
            .ToList();

        var violations = new List<string>();
        foreach (var file in files)
        {
            var source = File.ReadAllText(file);
            var name = Path.GetFileName(file);

            // 單純的 Configure<T>(...GetSection(...)) 沒有任何驗證。
            foreach (Match match in Regex.Matches(source, @"\.Configure<\w+>\(\s*[\w.]*GetSection\("))
            {
                violations.Add($"{name}: {match.Value} —— 請改用 AddValidatedOptions 或 AddOptions<T>().Bind(...).ValidateOnStart()");
            }

            // AddOptions<T>()...Bind(...) 的同一個敘述裡必須有 ValidateOnStart()。
            foreach (var statement in source.Split(';').Where(s => s.Contains("AddOptions<", StringComparison.Ordinal) && s.Contains(".Bind(", StringComparison.Ordinal)))
            {
                if (!statement.Contains("ValidateOnStart()", StringComparison.Ordinal))
                {
                    violations.Add($"{name}: {statement.Trim().Split('\n')[0].Trim()} …（缺少 ValidateOnStart()）");
                }
            }
        }

        Assert.True(
            violations.Count == 0,
            "從設定檔綁定的類別一律要在啟動時驗證（0.9.92 起）：設定寫錯要在部署當下失敗，不是帶著錯的值跑。"
                + Environment.NewLine + string.Join(Environment.NewLine, violations));
    }

    // ---------- helpers ----------

    private static SystemSettings ValidSystemSettings()
    {
        var settings = new SystemSettings();
        settings.SystemInformation.SystemName = "企業管理平台";
        var paths = settings.ExternalFileSystem;
        paths.DataRootPath = @"C:\temp\app";
        paths.DatabasePath = @"C:\temp\app\DB";
        paths.DownloadPath = @"C:\temp\app\Download";
        paths.UploadPath = @"C:\temp\app\Upload";
        paths.ProjectFilePath = @"C:\temp\app\ProjectFile";
        paths.ExceptionPath = @"C:\temp\app\Exception";
        paths.TokenUsagePath = @"C:\temp\app\TokenUsage";
        paths.AiCallLogPath = @"C:\temp\app\AiCallLog";
        paths.AiAgentConversationPath = @"C:\temp\app\AiAgentConversation";
        paths.AuditContentPath = @"C:\temp\app\AuditContent";
        paths.DataProtectionKeyPath = @"\\fileserver\share\Keys";
        paths.BackupPath = @"D:\backup\app";
        paths.AuditKeyPath = @"D:\secrets\AuditKey";
        return settings;
    }

    private static void AssertValid(ValidateOptionsResult result)
        => Assert.True(result.Succeeded, "預期通過驗證，實際錯誤：" + string.Join(" | ", result.Failures ?? []));

    private static void AssertInvalid(ValidateOptionsResult result, string expectedKey)
    {
        Assert.True(result.Failed, $"預期驗證失敗（{expectedKey}），實際卻通過。");
        Assert.Contains(result.Failures!, failure => failure.Contains(expectedKey, StringComparison.Ordinal));
    }

    private static IConfigurationBuilder ShippedConfiguration(string? environment = null)
    {
        var webRoot = Path.Combine(FindSourceRoot(), "MyProject.Web");
        var builder = new ConfigurationBuilder().AddJsonFile(Path.Combine(webRoot, "appsettings.json"), optional: false);
        if (environment is not null)
        {
            builder.AddJsonFile(Path.Combine(webRoot, $"appsettings.{environment}.json"), optional: false);
        }

        return builder;
    }

    /// <summary>以與 Program.cs 相同的註冊方式建立容器，執行所有啟動驗證（與正式啟動時呼叫的是同一個 IAsyncStartupValidator；.NET 11 起 IStartupValidator 已過時）。</summary>
    private static async Task ValidateRegisteredOptions(IConfigurationBuilder builder, Dictionary<string, string?> overrides)
    {
        var configuration = builder.AddInMemoryCollection(overrides).Build();

        var services = new ServiceCollection();
        services.AddConfiguredOptions(configuration);
        services.AddConfiguredEmail(configuration);
        services.AddScheduledJobs();
        services.AddValidatedOptions<GoogleOAuthSettings, GoogleOAuthSettingsValidator>(configuration, GoogleOAuthSettings.SectionName);

        using var provider = services.BuildServiceProvider();
        await provider.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None);
    }

    private static string FindSourceRoot() => SourceTree.SourceRoot;
}
