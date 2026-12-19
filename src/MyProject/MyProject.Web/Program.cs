using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Localization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using MyProject.Dtos.Commons;
using MyProject.Business.Services.DataAccess;
using MyProject.Business.Startup;
using MyProject.Models.Systems;
using MyProject.Share.Helpers;
using MyProject.Web.Ai;
using MyProject.Web.Auth;
using MyProject.Web.Configuration;
using MyProject.Web.Configuration.Parameters;
using MyProject.Web.Configuration.Validation;
using MyProject.Web.Diagnostics;
using MyProject.Web.Extensions;
using MyProject.Web.Filters;
using MyProject.Web.Hosting;
using MyProject.Web.Localization;
using NLog;
using NLog.Web;
using System.Text;
using System.Text.Json;

namespace MyProject.Web
{
    public class Program
    {
        public static void Main(string[] args)
        {
            ILogger<Program>? logger = null;

            // 啟動失敗時 catch 區塊要用到的東西，必須宣告在 try 之外（LOG-06）。
            ExceptionContextAccessor? exceptionContextAccessor = null;
            string? exceptionPath = null;
            var nlogReady = false;
            try
            {
                var builder = WebApplication.CreateBuilder(args);

                // 同站台時提供的前端靜態檔來自參考的 MyProject.Web.Client（0.10.10 起）。發佈後實際在 wwwroot；
                // 從原始碼執行時只有 Development 會自動讀建置產生的靜態資產清單，測試主機（Testing）等其他環境要明確呼叫。
                // 發佈輸出沒有那份清單，這一行不做任何事。
                builder.WebHost.UseStaticWebAssets();

                // 系統參數覆寫層（0.9.98 起）：疊在 appsettings、環境變數、命令列之上，管理員在「系統參數」頁修改的值。
                // ⚠️ 必須是最後加入的設定來源（最後加入的優先權最高）；內容在資料庫初始化之後才由 SystemParameterRuntime 載入。
                var systemParameterProvider = builder.Configuration.AddSystemParameterOverrides();
                // 相對路徑以 DataRootPath 為基準（0.10.59 起），與 Options 的換算相同。
                exceptionPath = ExternalFileSystem.Resolve(
                    builder.Configuration["SystemSettings:ExternalFileSystem:DataRootPath"],
                    builder.Configuration["SystemSettings:ExternalFileSystem:ExceptionPath"]);

                // PDF 報告的中文字型解析器。GlobalFontSettings.FontResolver 是 process 全域且
                // write-once，必須在建立第一個 XFont 之前註冊，所以擺在啟動最前段。
                // EnsureRegistered 是冪等的，整合測試重複啟動 host 也不會丟例外。
                EmbeddedFontResolver.EnsureRegistered();

                #region NLog 相關設定
                var nlogBasePrefixPath = builder.Configuration.GetValue<string>("NLog:BasePath");
                var baseNamespace = typeof(Program).Namespace ?? nameof(MyProject.Web);

                string? nlogBasePath = null;
                if (!string.IsNullOrWhiteSpace(nlogBasePrefixPath))
                {
                    nlogBasePath = Path.Combine(nlogBasePrefixPath, baseNamespace);
                    Directory.CreateDirectory(nlogBasePath);

                    // 設置內部日誌記錄器
                    NLog.Common.InternalLogger.LogLevel = NLog.LogLevel.Info;
                    NLog.Common.InternalLogger.LogFile = Path.Combine(nlogBasePath, $"{baseNamespace}-nlog-internal.log");

                    // 設置變量到當前配置
                    // ⚠️ 先存進區域變數、只讀一次：同一行程內前一個 host 的 finally 會在背景執行緒呼叫
                    // LogManager.Shutdown() 把設定清成 null（整合測試連續啟動多個 host 時），
                    // 「檢查不是 null 之後再讀一次」會在兩次讀取之間被清空而丟 NullReferenceException（0.9.90 修正）。
                    var nlogConfiguration = LogManager.Configuration;
                    if (nlogConfiguration is not null)
                    {
                        nlogConfiguration.Variables["BasePath"] = nlogBasePath;
                        nlogConfiguration.Variables["LogFilenamePrefix"] = $"{baseNamespace}-logfile";
                    }
                }

                builder.Logging.ClearProviders();

                // ⚠️ LoggingConfigurationSectionName 必須清空：appsettings 的 "NLog" 區段只放本檔讀的 BasePath，
                // 不是 NLog 設定。預設值 "NLog" 會讓 NLog.Web 在「目前沒有設定」時把該區段當成 NLog 設定解析，
                // 遇到 BasePath 直接丟 NLogConfigurationException 讓啟動失敗。正式環境一定有 nlog.config，
                // 但同一行程內前一個 host 結束時的 LogManager.Shutdown() 會把設定清空（整合測試會連續啟動多個 host）。
                builder.Host.UseNLog(new NLogAspNetCoreOptions { LoggingConfigurationSectionName = string.Empty });

                // BasePath 設好之後，host 建立前的失敗也能直接經 NLog 寫進日誌檔（見 catch）。
                // 沒設 BasePath 時檔名會落到磁碟根目錄，寧可不寫。
                nlogReady = nlogBasePath is not null && LogManager.Configuration is not null;
                #endregion

                // ⚠️ 必須排在 NLog 設定之後（0.9.77）：先前它是 Main 的第一行，設定不安全時直接丟例外，
                // 那時 NLog 還沒設定 BasePath，日誌檔裡完全沒有「為什麼啟動失敗」。
                StartupSafetyValidator.Validate(builder.Configuration, builder.Environment.EnvironmentName);

                #region 系統使用服務
                // Add services to the container.
                // 0.10.10 起（WASM 遷移 M11）這個主機只提供 API：前端是獨立的 Blazor WebAssembly 靜態站台（MyProject.Web.Client），
                // 同站台部署（ClientSettings:BaseUrl 留空）時才順便提供前端的靜態檔。計畫見 docs/migration/WASM遷移計畫.md。
                builder.Services.AddControllers(options =>
                {
                    options.Filters.Add<ApiExceptionFilterAttribute>();

                    // 強制改密碼／設定兩步驟驗證期間擋下 API（0.10.0 起）。
                    options.Filters.Add<ApiSessionGateFilter>();
                });
                builder.Services.Configure<ApiBehaviorOptions>(options =>
                {
                    options.SuppressModelStateInvalidFilter = true;
                });
                builder.Services.AddEndpointsApiExplorer();
                builder.Services.AddSwaggerGen(options =>
                {
                    options.SwaggerDoc("v1", new OpenApiInfo
                    {
                        Title = "MyProject API",
                        Version = "v1",
                        Description = "內部管理系統腳手架 API v1"
                    });
                    options.AddSecurityDefinition(JwtBearerDefaults.AuthenticationScheme, new OpenApiSecurityScheme
                    {
                        Name = "Authorization",
                        Type = SecuritySchemeType.Http,
                        Scheme = JwtBearerDefaults.AuthenticationScheme,
                        BearerFormat = "JWT",
                        In = ParameterLocation.Header,
                        Description = "請輸入 JWT Bearer token。"
                    });

                    options.AddSecurityRequirement(_ => new OpenApiSecurityRequirement
                    {
                        {
                            new OpenApiSecuritySchemeReference(JwtBearerDefaults.AuthenticationScheme, null, null),
                            new List<string>()
                        }
                    });
                });
                builder.Services.AddConfiguredLocalization();
                builder.Services.AddConfiguredOptions(builder.Configuration);
                builder.Services.AddConfiguredCors();
                builder.Services.AddConfiguredRateLimiting();
                builder.Services.AddConfiguredHealthChecks();
                builder.Services.AddConfiguredCache(builder.Configuration);
                builder.Services.AddConfiguredEmail(builder.Configuration);

                #region 加入使用 Cookie & JWT 認證需要的宣告
                // 註：此處原本設定了 CookiePolicyOptions（含 MinimumSameSitePolicy = None），
                // 但 pipeline 從未呼叫 UseCookiePolicy()，等於死碼；且 SameSite=None 本身
                // 會削弱 CSRF 姿態，不該啟用。0.4.34 移除。

                var jwtSettings = builder.Configuration
                    .GetSection(JwtSettings.SectionName)
                    .Get<JwtSettings>() ?? new JwtSettings();
                builder.Services
                    .AddOptions<JwtSettings>()
                    .Bind(builder.Configuration.GetSection(JwtSettings.SectionName))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();

                // 網頁登入的效期（0.10.8 起 SessionSettings，取代 CookieSettings；舊鍵仍相容，見 SessionSettings.ApplyLegacyCookieSettings）。
                builder.Services
                    .AddOptions<SessionSettings>()
                    .Bind(builder.Configuration.GetSection(SessionSettings.SectionName))
                    .PostConfigure(settings => SessionSettings.ApplyLegacyCookieSettings(settings, builder.Configuration))
                    .ValidateDataAnnotations()
                    .ValidateOnStart();

                var googleOAuthSettings = builder.Configuration
                    .GetSection(GoogleOAuthSettings.SectionName)
                    .Get<GoogleOAuthSettings>() ?? new GoogleOAuthSettings();
                builder.Services.AddValidatedOptions<GoogleOAuthSettings, GoogleOAuthSettingsValidator>(
                    builder.Configuration, GoogleOAuthSettings.SectionName);

                // 0.10.8 起（WASM 遷移 M9）只用 Token 登入、不發登入 Cookie：預設驗證機制是 JWT。
                // 登入 Cookie 的 scheme 一併移除（不保留到 M10）：沒有任何流程發它，留著只會讓舊的 .MyProject.Auth Cookie 還有地方被讀；
                // 系統健康監控改為只檢查 JWT。Google 登入過程用的暫存外部 Cookie（ExternalCookieScheme，5 分鐘）保留。
                var authenticationBuilder = builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
                    .AddJwtBearer(JwtBearerDefaults.AuthenticationScheme, options =>
                    {
                        options.RequireHttpsMetadata = !builder.Environment.IsDevelopment();
                        options.SaveToken = false;
                        options.TokenValidationParameters = new TokenValidationParameters
                        {
                            ValidateIssuer = true,
                            ValidIssuer = jwtSettings.Issuer,
                            ValidateAudience = true,
                            ValidAudience = jwtSettings.Audience,
                            ValidateIssuerSigningKey = true,
                            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtSettings.SigningKey)),
                            ValidateLifetime = true,
                            ClockSkew = TimeSpan.FromMinutes(jwtSettings.ClockSkewMinutes)
                        };
                        options.Events = new JwtBearerEvents
                        {
                            // ⚠️ 0.9.103 起只接受 access token。之前 refresh token（效期 7 天）也能直接當 Bearer 用，
                            // 等於 access token 的 60 分鐘效期形同虛設。
                            // 0.9.136 起也比對工作階段版本（與登入 Cookie 同一套快取，SessionSettings:ValidationIntervalMinutes）：
                            // 改密碼、強制登出、停用或刪除帳號後，已發出的 access token 立即失效，不再能用到過期。
                            // 0.10.8 起另檢查 token 所屬的那一串刷新 Token 是否已撤銷（登出、重用撤銷、換一串）：登出立即生效。
                            OnTokenValidated = async context =>
                            {
                                var principal = context.Principal;
                                if (!string.Equals(principal?.FindFirst(JwtTokenService.TokenTypeClaimType)?.Value, JwtTokenService.AccessTokenType, StringComparison.Ordinal))
                                {
                                    context.Fail("Only access tokens are accepted as bearer tokens.");
                                    return;
                                }

                                if (!int.TryParse(principal!.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var userId))
                                {
                                    context.Fail("The bearer token has no user id.");
                                    return;
                                }

                                var services = context.HttpContext.RequestServices;
                                var interval = TimeSpan.FromMinutes(services.GetRequiredService<IOptionsMonitor<SessionSettings>>().CurrentValue.ValidationIntervalMinutes);
                                var stampValid = await services.GetRequiredService<MyProject.Business.Services.Other.ISecurityStampService>().IsValidAsync(
                                    userId, principal.FindFirst(MagicObjectHelper.SecurityStampClaimType)?.Value, interval,
                                    cancellationToken: context.HttpContext.RequestAborted);
                                if (!stampValid)
                                {
                                    context.Fail("The session was revoked.");
                                    return;
                                }

                                // 0.10.8 以前發的 token 沒有串的識別：照舊只比版本，最晚到期（60 分鐘）就沒了。
                                var familyId = principal.FindFirst(JwtTokenService.FamilyClaimType)?.Value;
                                if (!string.IsNullOrEmpty(familyId)
                                    && !await services.GetRequiredService<MyProject.Business.Services.Other.IRefreshTokenStore>().IsFamilyActiveAsync(familyId, context.HttpContext.RequestAborted))
                                {
                                    context.Fail("The login was signed out.");
                                }
                            },
                            OnChallenge = async context =>
                            {
                                context.HandleResponse();
                                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                                context.Response.ContentType = "application/json; charset=utf-8";

                                var result = ApiResult.UnauthorizedResult("未提供有效的 Bearer token。");
                                result.TraceId = context.HttpContext.TraceIdentifier;
                                await context.Response.WriteAsync(JsonSerializer.Serialize(result));
                            },
                            OnForbidden = async context =>
                            {
                                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                                context.Response.ContentType = "application/json; charset=utf-8";

                                var result = ApiResult.ForbiddenResult("目前使用者沒有權限存取此 API。");
                                result.TraceId = context.HttpContext.TraceIdentifier;
                                await context.Response.WriteAsync(JsonSerializer.Serialize(result));
                            }
                        };
                    });

                #region Google OAuth2 第三方登入（僅在已設定時註冊）
                if (googleOAuthSettings.IsConfigured)
                {
                    authenticationBuilder
                        .AddCookie(MagicObjectHelper.ExternalCookieScheme, options =>
                        {
                            options.Cookie.Name = ".MyProject.External";
                            options.Cookie.IsEssential = true;
                            options.ExpireTimeSpan = TimeSpan.FromMinutes(5);
                        })
                        .AddGoogle(GoogleDefaults.AuthenticationScheme, options =>
                        {
                            options.ClientId = googleOAuthSettings.ClientId;
                            options.ClientSecret = googleOAuthSettings.ClientSecret;
                            options.SignInScheme = MagicObjectHelper.ExternalCookieScheme;
                            options.CallbackPath = "/signin-google";
                            options.SaveTokens = false;
                        });
                }
                #endregion

                builder.Services.AddAuthorization();
                #endregion

                // 物件對應（0.10.23 起以 Mapperly 取代 AutoMapper）：對應在編譯時產生（MyProject.Business/Mappers），
                // 都是靜態方法，不需要在這裡註冊，也沒有授權金鑰。

                #endregion

                #region 加入設定強型別注入宣告
                #endregion

                #region 系統使用的目錄準備
                // 取得 系統設定物件 SystemSettings
                var systemSettings = builder.Configuration.GetSection(nameof(SystemSettings)).Get<SystemSettings>()
                    ?? new SystemSettings();
                // 手動綁定不經 Options 的 PostConfigure，相對路徑要自己換算（0.10.59 起）。
                systemSettings.ExternalFileSystem.ResolveRelativePaths();
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.DataRootPath, "data root");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.DatabasePath, "database");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.DownloadPath, "download");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.UploadPath, "upload");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.ProjectFilePath, "project file");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.ExceptionPath, "exception stack trace");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.TokenUsagePath, "LLM usage raw payload");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.AiCallLogPath, "AI call log");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.AiAgentConversationPath, "AI agent conversation");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.AuditContentPath, "audit content");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.DataProtectionKeyPath, "data protection key");
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.BackupPath, "backup");
                // 只建目錄；稽核金鑰在第一次寫稽核時才產生（AuditIntegrityKeyStore），dotnet ef 不會產生金鑰。
                EnsureDirectoryExists(systemSettings.ExternalFileSystem.AuditKeyPath, "audit integrity key");
                #endregion

                #region Data Protection 金鑰環
                // ⚠️ 註冊順序不影響：Cookie handler 在執行期才解析 IDataProtectionProvider，
                // 所以放在這裡（systemSettings 已讀出之後）即可，不必搬到 AddAuthentication 之前。
                builder.Services.AddConfiguredDataProtection(systemSettings);
                #endregion

                #region EF Core 宣告
                builder.Services.AddConfiguredDatabase(systemSettings);
                #endregion

                #region 客製服務註冊
                builder.Services.AddApplicationServices();
                builder.Services.AddSystemParameters(systemParameterProvider);
                #endregion

                var app = builder.Build();
                logger = app.Services.GetRequiredService<ILogger<Program>>();
                logger.LogInformation("Application host built successfully.");

                // 舊的 CookieSettings 鍵仍相容（0.10.8 起改名 SessionSettings），提醒部署者換成新鍵。
                var legacySessionKeys = SessionSettings.ApplyLegacyCookieSettings(new SessionSettings(), builder.Configuration);
                if (legacySessionKeys.Count > 0)
                {
                    logger.LogWarning(
                        "Legacy settings are still in use and override SessionSettings: {Keys}. Rename them to the SessionSettings section.",
                        string.Join(", ", legacySessionKeys));
                }
                exceptionContextAccessor = app.Services.GetRequiredService<ExceptionContextAccessor>();

                // 射後不理的 Task 與背景執行緒的未處理例外（LOG-04）。
                app.Services.GetRequiredService<ProcessExceptionHooks>().Register(app.Lifetime);

                // 日誌管線自我監控（LOG-22）：累計 NLog 內部錯誤（寫檔失敗、設定錯誤）。
                app.Services.GetRequiredService<LoggingPipelineMonitor>()
                    .Register(app.Lifetime, app.Services.GetRequiredService<TimeProvider>());

                // 必須在啟動時初始化，不能等到有人開啟「日誌等級設定」頁面才懶載入 ——
                // 它同時負責訂閱 NLog 的 ConfigurationChanged，在 autoReload 重載後把
                // BasePath / LogFilenamePrefix 變數補回去，否則日誌會改寫到磁碟根目錄。
                app.Services.GetRequiredService<LogLevelRuntimeState>().Initialize();

                // 設定驗證提早到資料庫初始化之前（0.9.92 起）：ValidateOnStart 預設要到 app.Run() 才執行，
                // 那時 migration 與 seed 都已跑完。設定寫錯就不該先動到資料庫。app.Run() 時框架會再驗一次，無害。
                // .NET 11 起 IStartupValidator 已過時（SYSLIB0066），改用 IAsyncStartupValidator；Main 是同步的（見下方例外情境的說明），在這裡等它完成。
                app.Services.GetRequiredService<IAsyncStartupValidator>().ValidateAsync(CancellationToken.None).GetAwaiter().GetResult();

                #region 資料庫準備與補登例外
                // 啟動流程中拋出的例外（migration、seed、RBAC 回填）都歸類為「系統啟動」。
                // 這時還沒有任何使用者，所以帳號與頁面留空。
                // ⚠️ 必須在這個同步的 Main 裡設定：情境存在 AsyncLocal，在非同步方法裡設定的值不會流回呼叫端。
                app.Services.GetRequiredService<ExceptionContextAccessor>()
                    .Set(new ExceptionContext(ExceptionSources.Startup, null, null, null));

                // migrate、WAL、預設角色、support 帳號、RBAC 回填，全部在 Business/Startup（有測試、有跨行程鎖）。
                // 衍生專案的種子資料請實作 IDatabaseSeeder，不要再加回這裡。
                app.Services.GetRequiredService<IDatabaseInitializer>()
                    .InitializeAsync(CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();

                // 套用系統參數覆寫（0.9.98 起）。必須在 migration 之後（要讀資料表），也要在下面補登例外之前
                // （告警會讀告警門檻與系統名稱）。不合法的覆寫會被略過並標示，不會讓啟動失敗。
                app.Services.GetRequiredService<SystemParameterRuntime>()
                    .LoadAsync(CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();

                // 補登上次來不及寫進資料庫的例外（啟動失敗、程序層級例外；LOG-06）
                var crashMarkers = CrashMarkerStore.ReadAll(exceptionPath);
                if (crashMarkers.Count > 0)
                {
                    using var scope = app.Services.CreateScope();
                    var exceptionLogService = scope.ServiceProvider.GetRequiredService<ExceptionLogService>();
                    var exceptionAlertService = app.Services.GetRequiredService<ExceptionAlertService>();
                    foreach (var (markerPath, entry) in crashMarkers)
                    {
                        // RecordAsync 絕不拋出；失敗也刪檔，避免每次啟動都重複補登同一筆。
                        var outcome = exceptionLogService.RecordAsync(entry).GetAwaiter().GetResult();
                        CrashMarkerStore.Delete(markerPath);

                        // 補登的都是 Critical（程序結束、啟動失敗），立即告警（LOG-12）。
                        // 寄信佇列此時已可入列，app.Run() 後由寄信背景作業送出。
                        exceptionAlertService.Evaluate(outcome);
                    }

                    logger.LogInformation("Imported {Count} pending crash records.", crashMarkers.Count);
                }
                #endregion

                // 啟動流程結束，清掉情境；之後每個請求會自己設定。
                app.Services.GetRequiredService<ExceptionContextAccessor>().Clear();

                #region 註冊中介軟體
                // 自動轉 https 與 HSTS 由同一個開關控制（0.10.78 起，Security:RedirectToHttps，預設 false）：
                // 關閉時 http 與 https 各自都能開；開啟前要確認 https 憑證有效，否則用 http 開的人被轉過去也打不開（見 SecuritySettings）。
                var redirectToHttps = app.Services.GetRequiredService<IOptions<SecuritySettings>>().Value.RedirectToHttps;

                // Configure the HTTP request pipeline.
                if (!app.Environment.IsDevelopment())
                {
                    // 未處理的例外：API 回 500 ApiResult；其他（Google 登入的導向端點）把追蹤碼放進網址導到前端的 /Error?trace=…，
                    // 雙站台時導到 ClientSettings:BaseUrl 的錯誤頁。見 ErrorPageRedirect。
                    app.UseExceptionHandler(new ExceptionHandlerOptions { ExceptionHandler = ErrorPageRedirect.HandleAsync });
                    if (redirectToHttps)
                    {
                        // HSTS 預設 30 天，只在 https 回應送出（瀏覽器對 localhost 與 IP 不採用），see https://aka.ms/aspnetcore-hsts.
                        app.UseHsts();
                    }
                }

                app.UseConfiguredForwardedHeaders();
                app.UseSecurityHeaders();
                app.UseConfiguredSwagger(logger);
                app.UseHttpRequestLogging<Program>();

                // 排在請求日誌之後（被擋的請求記一筆 Information 400）。
                app.UseRejectInvalidHost();

                // API 路徑上沒有本文的錯誤狀態碼（找不到路由、方法不符…）補上 ApiResult（0.10.10 起；0.10.9 以前是重跑成 /not-found 頁）。
                // 有本文的錯誤（JWT 的 401/403 事件、ApiExceptionFilter、ApiValidationFilter、HasPermissionAttribute、限流的 OnRejected）不受影響。
                app.UseApiStatusCodePages();
                if (redirectToHttps)
                {
                    app.UseHttpsRedirection();
                }

                app.UseConfiguredLocalization();

                // ⚠️ CORS 必須排在驗證與限流之前：跨來源的預檢（OPTIONS）由這裡直接回應，不可被 401 或 429 擋下。
                app.UseConfiguredCors();

                app.UseAuthentication();

                // ⚠️ 限流必須在 UseAuthentication 之後（0.10.8 獨立審查）：限流的分區鍵「已登入用每人、未登入用 IP」要讀已驗證的使用者，
                // 放在前面的話全部都是匿名、全部依 IP 分區 —— 同一個出口 IP（NAT、反向代理）的所有人共用一份配額。
                app.UseRateLimiter();
                app.UseAuthorization();

                // 把已驗證的使用者補進例外情境，讓內層的 LogError 帶得出帳號（LOG-01）。
                // ⚠️ 必須在 UseAuthorization 之後：JWT 端點的 User 要到授權中介軟體才驗證出來。
                app.UseExceptionContextUser();

                // 以存取 Token 呼叫 API 時，每個請求載入目前使用者（0.10.0 起，WASM 遷移 M1）。
                // ⚠️ 與上一行同理，必須在 UseAuthorization 之後。
                app.UseMiddleware<ApiActorMiddleware>();

                // 前端診斷記錄開著時（0.10.37 起），這位使用者的 API 回應帶 X-Client-Diagnostics（要在載入目前使用者之後）。
                app.UseClientDiagnosticsHeader();

                // 同站台時提供前端的靜態檔與 SPA 回退（雙站台不提供，非 API 路徑 404）。⚠️ 排在最後：見 FrontendHostingExtensions.UseFrontend。
                app.UseFrontend();

                // /UploadFiles（把 DownloadPath 直接掛成靜態檔案）0.10.8 起移除：只認登入 Cookie、沒有任何地方連到它；
                // 下載一律走一次性票證（DownloadsController）。

                // 預設拒絕：Controller 未明確標註授權就不給進。
                // 刻意「只」套在 Controller 上，不用 AuthorizationOptions.FallbackPolicy。
                // 頁面（全部在 WASM 前端）不在 HTTP 層擋：前端只是靜態檔（index.html），
                // 由 ClientMainLayout 在登入檢查（Token 與 /me）通過前不渲染任何內容，未登入就帶 returnUrl 回登入頁。
                app.MapControllers()
                    .RequireRateLimiting("api")
                    .RequireAuthorization();
                app.MapHealthChecks("/health/live", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains("live")
                });
                app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
                {
                    Predicate = check => check.Tags.Contains("ready")
                });
                #endregion

                logger.LogInformation("Application startup completed. Listening for requests.");
                app.Run();

                void EnsureDirectoryExists(string? directoryPath, string directoryName)
                {
                    if (string.IsNullOrWhiteSpace(directoryPath))
                    {
                        return;
                    }

                    if (Directory.Exists(directoryPath))
                    {
                        return;
                    }

                    Directory.CreateDirectory(directoryPath);
                    logger?.LogInformation("Created {DirectoryName} directory at {DirectoryPath}", directoryName, directoryPath);
                }
            }
            // ⚠️ HostAbortedException 不是失敗：dotnet ef（migration 工具）執行 Main 取得 host 後，
            // 會在 Build() 丟出它來中止程式。不排除的話，每次產生 migration 都會留下一筆假的「啟動失敗」。
            catch (Exception ex) when (ex is not HostAbortedException)
            {
                // 例外紀錄的背景寫入器要到 app.Run() 才啟動，程序隨即結束，入列的紀錄寫不進資料庫。
                // 先寫補登檔，下次成功啟動時補進系統例外紀錄（LOG-06）。
                CrashMarkerStore.Write(
                    exceptionPath,
                    ex,
                    ExceptionSources.Startup,
                    "Application is stopping because of an unhandled exception.",
                    typeof(Program).FullName!);

                if (logger != null)
                {
                    // 抑制例外紀錄的收錄：已有補登檔，若剛好寫入器在跑，會變成兩列。日誌檔照常寫。
                    using var suppression = exceptionContextAccessor?.Suppress();
                    logger.LogCritical(ex, "Application is stopping because of an unhandled exception.");
                }
                else if (nlogReady)
                {
                    // host 尚未建立（設定驗證、服務註冊、Build 失敗），ILogger 還不存在，直接經 NLog 寫檔。
                    LogManager.GetLogger(typeof(Program).FullName!)
                        .Fatal(ex, "Application failed to start before the host was built.");
                }

                throw;
            }
            finally
            {
                if (logger != null)
                    logger.LogInformation("Application is shutting down.");
                LogManager.Shutdown();
            }
        }
    }
}
