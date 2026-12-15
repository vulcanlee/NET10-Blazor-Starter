using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Http;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using MyProject.Dtos.Commons;
using MyProject.Web.Client.Auth;
using MyProject.Web.Client.Commons;

namespace MyProject.Web.Client.Api;

/// <summary>
/// WASM 前端呼叫 Web API 的唯一入口（0.10.1 起）：自動帶存取 Token、401 時刷新後重試一次、
/// 被要求先改密碼或設定兩步驟驗證時整頁導到那兩頁、連不上伺服器時回失敗結果而不是丟例外（畫面不卡死）。
/// 回傳一律是伺服器的 <see cref="ApiResult{T}"/>。
/// </summary>
public class ApiClient
{
    /// <summary>連不上伺服器、但瀏覽器沒有離線時的訊息（伺服器停機、網路中間斷了…）。</summary>
    public const string OfflineMessage = "目前無法連線到伺服器，請稍後再試。";

    /// <summary>連不上伺服器、而且瀏覽器確定離線時的訊息（0.10.11 起；畫面另有離線提示列）。</summary>
    public const string BrowserOfflineMessage = "目前離線，請恢復連線後再試。";

    /// <summary>伺服器已確定連不上（0.10.63 起，<see cref="ServerReachability"/>）：請求沒有送出就回這個訊息，不用等逾時。</summary>
    public const string NotSentMessage = "目前無法連線到伺服器，這個操作沒有執行。";

    /// <summary>連不上時自動探測用的請求（0.10.63 起）：不需登入、很輕，在 /api/ 底下（同站台與雙站台都能用）。</summary>
    internal const string ProbeUrl = "api/v1/Auth/login-settings";

    private static readonly HttpRequestOptionsKey<bool> ProbeOption = new("MyProject.Probe");

    private readonly HttpClient http;
    private readonly ClientSession session;
    private readonly NavigationManager navigation;
    private readonly ILogger<ApiClient> logger;
    private readonly ClientConnectivity? connectivity;
    private readonly ClientErrorCapture? errorCapture;
    private readonly ClientDiagnosticsState? diagnostics;
    private readonly ClientActivity? activity;
    private readonly ServerReachability? reachability;

    /// <param name="connectivity">瀏覽器的連線狀態（0.10.11 起）；沒有時一律用 <see cref="OfflineMessage"/>。</param>
    /// <param name="errorCapture">前端錯誤回報（0.10.36 起）：每次呼叫記進操作軌跡，連不上時由 JS 記成一段連線中斷；沒有時不記。</param>
    /// <param name="diagnostics">前端診斷記錄的狀態（0.10.37 起）：帶 Token 的回應有沒有 <c>X-Client-Diagnostics</c> 標頭，決定要不要把日誌送去伺服器。</param>
    /// <param name="activity">前景請求計數（0.10.60 起）：頂端細進度條依它顯示；背景請求由呼叫端以 <see cref="ClientActivity.Background"/> 排除。</param>
    /// <param name="reachability">伺服器連不連得上（0.10.63 起）：每次呼叫回報結果；連不上的期間不送出一般請求、立刻回 <see cref="NotSentMessage"/>。</param>
    public ApiClient(HttpClient http, ClientSession session, NavigationManager navigation, ILogger<ApiClient> logger, ClientConnectivity? connectivity = null,
        ClientErrorCapture? errorCapture = null, ClientDiagnosticsState? diagnostics = null, ClientActivity? activity = null, ServerReachability? reachability = null)
    {
        this.http = http;
        this.session = session;
        this.navigation = navigation;
        this.logger = logger;
        this.connectivity = connectivity;
        this.errorCapture = errorCapture;
        this.diagnostics = diagnostics;
        this.activity = activity;
        this.reachability = reachability;
        reachability?.UseProbe(() => SendAnonymousAsync<object>(HttpMethod.Get, ProbeUrl, null, probe: true));
    }

    /// <summary>回應標頭：這位使用者的前端診斷記錄開著（0.10.37 起，見 <see cref="ClientDiagnosticsState"/>）。</summary>
    internal const string ClientDiagnosticsHeaderName = "X-Client-Diagnostics";

    /// <summary>前端診斷記錄送出日誌的網址（0.10.37 起）：不記操作軌跡，否則每送一次就多一筆。</summary>
    internal const string DiagnosticLogsUrl = "api/v1/shell/diagnostic-logs";

    /// <summary>回應標頭：伺服器這次請求的追蹤碼（0.10.36 起，記進操作軌跡）。</summary>
    internal const string TraceCodeHeaderName = "X-Trace-Code";

    /// <summary>不記進操作軌跡的呼叫：送出回報本身（否則每送一次就多一筆軌跡）。</summary>
    private static bool IsQuiet(string url)
        => url.Contains(Layout.ClientErrorReporter.ReportsUrl, StringComparison.OrdinalIgnoreCase)
            || url.Contains(DiagnosticLogsUrl, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 送出並記進操作軌跡（0.10.36 起）：方法、路徑（JS 端去掉查詢字串）、狀態碼、耗時、伺服器追蹤碼。
    /// 連不上伺服器（<see cref="HttpRequestException"/>、逾時）記狀態 0，JS 據此開始一段連線中斷，下一次有回應時結束並回報；
    /// 呼叫端自己取消的不算。例外照樣往外丟，由原本的 catch 處理。
    /// </summary>
    private async Task<HttpResponseMessage> TrackAsync(HttpRequestMessage request, Func<Task<HttpResponseMessage>> send, CancellationToken cancellationToken)
    {
        var quiet = IsQuiet(request.RequestUri?.OriginalString ?? string.Empty);
        ThrowIfServerUnreachable(request.RequestUri?.OriginalString ?? string.Empty, probe: request.Options.TryGetValue(ProbeOption, out _));

        var started = Stopwatch.GetTimestamp();
        // 頂端進度條（0.10.60 起）：送出回報本身不算；背景範圍內 Begin 回 null。
        using var foreground = quiet ? null : activity?.Begin();
        try
        {
            var response = await send();
            ReportReachability(response);
            Track(request, (int)response.StatusCode, started,
                response.Headers.TryGetValues(TraceCodeHeaderName, out var values) ? values.FirstOrDefault() : null);

            // 前端診斷記錄（0.10.37 起）：只看帶 Token、身分有效的回應（匿名呼叫沒有這個標頭，不能拿來關閉）。
            if (diagnostics is not null && request.Headers.Authorization is not null && response.StatusCode != HttpStatusCode.Unauthorized)
            {
                diagnostics.Update(response.Headers.TryGetValues(ClientDiagnosticsHeaderName, out var flags) ? flags.FirstOrDefault() : null);
            }

            return response;
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            Track(request, 0, started, null);
            reachability?.ReportUnreachable($"{ex.GetType().Name}: {ex.Message}");
            throw;
        }
    }

    /// <summary>
    /// 收到回應就是連得上；只有閘道回 502／503／504 的非 JSON 錯誤頁（IIS 應用程式集區停止、反向代理找不到後端）算連不上。
    /// 伺服器自己回的 503 一定是 ApiResult（JSON）。
    /// </summary>
    private void ReportReachability(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout
            && response.Content.Headers.ContentType?.MediaType != "application/json")
        {
            reachability?.ReportUnreachable($"HTTP {(int)response.StatusCode}");
        }
        else
        {
            reachability?.ReportReachable();
        }
    }

    /// <summary>
    /// 伺服器已確定連不上（0.10.63 起）：一般請求不送出，立刻失敗（由各入口的 catch 回 <see cref="NotSentMessage"/>，不用等逾時）；
    /// 探測與送出回報照送。在取 Token 之前檢查（Token 快到期時不先試著刷新）。使用者按下去的才閃一下狀態列，背景請求（推播、定期更新）不閃。
    /// </summary>
    private void ThrowIfServerUnreachable(string url, bool probe = false)
    {
        if (reachability is not { IsUnreachable: true } || probe || IsQuiet(url))
        {
            return;
        }

        if (!ClientActivity.IsInBackground)
        {
            reachability.Flash();
        }

        throw new ServerUnreachableException();
    }

    /// <summary>已確定連不上時，請求不送出就失敗的訊息；瀏覽器離線時說離線。</summary>
    private string NotSentMessageForUser => connectivity is { IsOnline: false } ? BrowserOfflineMessage : NotSentMessage;

    private void Track(HttpRequestMessage request, int status, long started, string? traceCode)
    {
        var url = request.RequestUri?.OriginalString ?? string.Empty;
        if (errorCapture is null || IsQuiet(url))
        {
            return;
        }

        var elapsed = (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        errorCapture.Api(request.Method.Method, url, status, elapsed, traceCode);

        // 前端診斷記錄的操作軌跡（0.10.37 起，Trace；平常不輸出）。只記路徑，不記查詢字串。
        logger.LogTrace("API call completed. Method={Method}, Path={Path}, Status={Status}, ElapsedMilliseconds={ElapsedMilliseconds}, TraceId={TraceId}",
            request.Method.Method, request.RequestUri?.IsAbsoluteUri == true ? request.RequestUri.AbsolutePath : url.Split('?', '#')[0], status, elapsed, traceCode);
    }

    /// <summary>連不上伺服器時給使用者的訊息：瀏覽器確定離線就說離線，否則照舊。</summary>
    private string UnreachableMessage => connectivity is { IsOnline: false } ? BrowserOfflineMessage : OfflineMessage;

    public Task<ApiResult<T>> GetAsync<T>(string url) => SendAsync<T>(HttpMethod.Get, url, null);

    public Task<ApiResult<T>> PostAsync<T>(string url, object? body = null) => SendAsync<T>(HttpMethod.Post, url, body);

    public Task<ApiResult<T>> PutAsync<T>(string url, object? body) => SendAsync<T>(HttpMethod.Put, url, body);

    public Task<ApiResult<T>> DeleteAsync<T>(string url) => SendAsync<T>(HttpMethod.Delete, url, null);

    /// <summary>
    /// 不需登入的 API（0.10.8 起：登入頁設定、啟動頁的系統名稱…）：不帶 Token，401／403 不刷新也不導頁 ——
    /// 匿名頁上的呼叫失敗不可把人帶去登入頁。連不上伺服器時一樣回失敗結果。
    /// </summary>
    public Task<ApiResult<T>> GetAnonymousAsync<T>(string url) => SendAnonymousAsync<T>(HttpMethod.Get, url, null);

    /// <inheritdoc cref="GetAnonymousAsync{T}(string)"/>
    public Task<ApiResult<T>> PostAnonymousAsync<T>(string url, object? body) => SendAnonymousAsync<T>(HttpMethod.Post, url, body);

    /// <summary>
    /// 可能要跑很久的請求（0.10.4 起，例如稽核紀錄的完整性驗證，時間與紀錄筆數成正比）：最多等 <see cref="LongRunningTimeout"/>，
    /// 不受一般請求 100 秒的逾時限制。其他規則（自動帶 Token、401 刷新、離線）與一般請求相同。
    /// </summary>
    public Task<ApiResult<T>> PostLongRunningAsync<T>(string url, object? body = null) => SendAsync<T>(HttpMethod.Post, url, body, longRunning: true);

    /// <summary>
    /// 可以中途取消的長時間請求（0.10.5 起，例如 AI 對話紀錄的內文搜尋：逐檔掃描，離開頁面時停止）：同 <see cref="PostLongRunningAsync{T}(string, object?)"/>，
    /// <paramref name="cancellationToken"/> 取消時中斷請求（伺服器端同步停止），回失敗結果「已取消。」、不丟例外，由呼叫端依自己的取消原因處理。
    /// </summary>
    public Task<ApiResult<T>> PostLongRunningAsync<T>(string url, object? body, CancellationToken cancellationToken) => SendAsync<T>(HttpMethod.Post, url, body, longRunning: true, cancellationToken);

    /// <summary>長時間請求的上限。</summary>
    public static readonly TimeSpan LongRunningTimeout = TimeSpan.FromMinutes(30);

    private HttpClient? longRunningHttp;

    /// <summary>
    /// 最近一次失敗的 API 回應帶回的追蹤碼（0.10.2 起）：<c>ViewNotification</c> 顯示錯誤時取用一次就清掉，
    /// 使用者按「複製」的內容裡就有伺服器日誌查得到的同一個碼。WASM 只有一個使用者、單一執行緒，所以用 static。
    /// 只在失敗後 <see cref="TraceCodeLifetime"/> 內有效：沒有跳通知的失敗（例如背景讀取）留下的碼，不會被之後無關的錯誤拿去用。
    /// 0.10.66 起一併記下是不是伺服器錯誤（5xx）：是的話通知直接把碼顯示在畫面上，使用者回報時不必先按「複製」。
    /// </summary>
    private static (string Code, bool ServerError, long At)? lastFailure;

    internal static readonly TimeSpan TraceCodeLifetime = TimeSpan.FromSeconds(10);

    /// <summary>取出最近一次失敗的追蹤碼與是否為伺服器錯誤（取一次就清掉；過期或沒有時回 null）。</summary>
    public static (string Code, bool ServerError)? TakeLastFailure()
    {
        var taken = lastFailure;
        lastFailure = null;
        return taken is { } failure && Environment.TickCount64 - failure.At <= (long)TraceCodeLifetime.TotalMilliseconds
            ? (failure.Code, failure.ServerError)
            : null;
    }

    /// <summary>
    /// 下載檔案（0.10.2 起，例如匯出 Excel）：成功時回檔案內容與伺服器給的檔名；
    /// 失敗時伺服器回的是 <see cref="ApiResult{T}"/>，訊息照樣帶回（例如筆數超過上限）。
    /// </summary>
    public async Task<ApiDownload> DownloadAsync(string url, object? body = null)
    {
        try
        {
            var response = await SendWithRefreshAsync(HttpMethod.Post, url, body);
            if (response is null)
            {
                return ApiDownload.Failed("登入已失效，請重新登入。", (int)HttpStatusCode.Unauthorized);
            }

            if (response.IsSuccessStatusCode && response.Content.Headers.ContentType?.MediaType != "application/json")
            {
                var fileName = response.Content.Headers.ContentDisposition?.FileNameStar
                    ?? response.Content.Headers.ContentDisposition?.FileName?.Trim('"')
                    ?? "download";
                return new ApiDownload(true, string.Empty, await response.Content.ReadAsByteArrayAsync(), fileName,
                    response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream", (int)response.StatusCode);
            }

            var result = await ReadAsync<object>(response, url);
            Remember(result);
            // 失敗原因在 ErrorMessage（Message 是「驗證失敗」之類的分類字）。
            return ApiDownload.Failed(result.UserMessage(), result.StatusCode);
        }
        catch (ServerUnreachableException)
        {
            return ApiDownload.Failed(NotSentMessageForUser, 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JSException)
        {
            logger.LogWarning(ex, "API download failed because the server could not be reached. Url={Url}", url);
            return ApiDownload.Failed(UnreachableMessage, 0);
        }
    }

    /// <summary>
    /// 由瀏覽器直接送出的請求（0.10.3 起，帶附件的 multipart：檔案不經過 WASM 記憶體，見 <see cref="Commons.BrowserFiles"/>）。
    /// <paramref name="send"/> 以傳入的存取 Token 送出一次；規則與一般 API 呼叫相同：401 時刷新後重送一次、
    /// 被要求先改密碼或設定兩步驟驗證時整頁導過去、連不上伺服器時回失敗結果。
    /// </summary>
    public async Task<ApiResult<T>> SendFormAsync<T>(string url, Func<string?, Task<Commons.RawResponse>> send)
    {
        // 頂端進度條也算這個請求（0.10.65 起；原本只有經過 TrackAsync 的請求才算）。
        using var foreground = activity?.Begin();
        try
        {
            ThrowIfServerUnreachable(url);
            var raw = await send(await session.GetAccessTokenAsync());
            if (raw.Status is not (502 or 503 or 504))
            {
                reachability?.ReportReachable();
            }

            if (raw.Status == (int)HttpStatusCode.Unauthorized)
            {
                if (await RefreshOrFailAsync<T>() is { } refreshFailed)
                {
                    return refreshFailed;
                }

                raw = await send(await session.GetAccessTokenAsync());
            }

            var result = Parse<T>(raw, url);
            Remember(result);
            if (raw.Status == (int)HttpStatusCode.Forbidden)
            {
                RedirectForForcedSetup(result.ErrorCode);
            }

            return result;
        }
        catch (JSException ex)
        {
            logger.LogWarning(ex, "API form request failed because the server could not be reached. Url={Url}", url);
            reachability?.ReportUnreachable($"{ex.GetType().Name}: {ex.Message}");
            return ApiResult<T>.FailureResult(UnreachableMessage, 0);
        }
        catch (ServerUnreachableException)
        {
            return ApiResult<T>.FailureResult(NotSentMessageForUser, 0);
        }
    }

    /// <summary>
    /// NDJSON 串流（0.10.5 起，AI 分析逐字顯示）：伺服器每送出一行就呼叫一次 <paramref name="onItem"/>。
    /// 規則與一般 API 呼叫相同：自動帶 Token、401 時刷新後重送一次、被要求先改密碼或設定兩步驟驗證時整頁導過去；
    /// 伺服器拒絕（403、404、400…）時回的是一般的 <see cref="ApiResult{T}"/>，訊息照樣帶回。
    /// 只有標頭受一般請求 100 秒的逾時限制，之後的內容可以一直收（AI 第一個字可能要等好幾分鐘）。
    /// <paramref name="cancellationToken"/> 取消時中斷請求（伺服器端同步取消 AI 呼叫），回失敗結果、不丟例外，由呼叫端依自己的取消原因處理。
    /// </summary>
    public async Task<ApiResult<object>> StreamAsync<T>(string url, object? body, Func<T, Task> onItem, CancellationToken cancellationToken)
    {
        try
        {
            var first = await SendStreamOnceAsync(url, body, cancellationToken);
            if (first.StatusCode == HttpStatusCode.Unauthorized)
            {
                first.Dispose();
                if (await RefreshOrFailAsync<object>() is { } refreshFailed)
                {
                    return refreshFailed;
                }

                first = await SendStreamOnceAsync(url, body, cancellationToken);
            }

            using var response = first;

            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentType?.MediaType != "application/x-ndjson")
            {
                return await ReadResultAsync<object>(response, url);
            }

            await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            while (await reader.ReadLineAsync(cancellationToken) is { } line)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.IsNullOrWhiteSpace(line))
                {
                    continue;
                }

                if (JsonSerializer.Deserialize<T>(line, JsonSerializerOptions.Web) is { } item)
                {
                    await onItem(item);
                }
            }

            return ApiResult<object>.SuccessResult(null!);
        }
        catch (ServerUnreachableException)
        {
            return ApiResult<object>.FailureResult(NotSentMessageForUser, 0);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return ApiResult<object>.FailureResult("已取消。", 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException or JSException)
        {
            // 取消在傳輸層可能先變成 HttpRequestException：呼叫端已經放棄的話，當成取消。
            if (cancellationToken.IsCancellationRequested)
            {
                return ApiResult<object>.FailureResult("已取消。", 0);
            }

            logger.LogWarning(ex, "API stream failed because the server could not be reached. Url={Url}", url);
            return ApiResult<object>.FailureResult(UnreachableMessage, 0);
        }
    }

    private async Task<HttpResponseMessage> SendStreamOnceAsync(string url, object? body, CancellationToken cancellationToken)
    {
        // 串流（AI 回應、推播）有自己的畫面，連不上時不閃狀態列。
        using (ClientActivity.Background())
        {
            ThrowIfServerUnreachable(url);
        }

        using var request = await CreateRequestAsync(HttpMethod.Post, url, body);

        // 串流（AI 回應、推播）有自己的畫面，不算前景請求（頂端進度條不跟著它跑，0.10.60 起）。
        using var background = ClientActivity.Background();

        // 讓瀏覽器的 fetch 邊收邊交給程式（不等整個回應收齊）。
        request.SetBrowserResponseStreamingEnabled(true);
        return await TrackAsync(request, () => http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken), cancellationToken);
    }

    private ApiResult<T> Parse<T>(Commons.RawResponse raw, string url)
    {
        try
        {
            if (JsonSerializer.Deserialize<ApiResult<T>>(raw.Body, JsonSerializerOptions.Web) is { } result)
            {
                return result;
            }
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "API response was not an ApiResult. Url={Url}, Status={Status}", url, raw.Status);
        }

        // IIS 擋下過大的請求時回的是 HTML 錯誤頁（404.13），不是 ApiResult。
        return ApiResult<T>.FailureResult(FallbackMessage(raw.Status, upload: true), raw.Status);
    }

    private async Task<ApiResult<T>> SendAsync<T>(HttpMethod method, string url, object? body, bool longRunning = false, CancellationToken cancellationToken = default)
    {
        try
        {
            var response = await SendWithRefreshAsync(method, url, body, longRunning, cancellationToken);
            if (response is null)
            {
                return ApiResult<T>.UnauthorizedResult("登入已失效，請重新登入。");
            }

            return await ReadResultAsync<T>(response, url);
        }
        catch (ServerUnreachableException)
        {
            return ApiResult<T>.FailureResult(NotSentMessageForUser, 0);
        }
        catch (Exception ex) when (cancellationToken.IsCancellationRequested && ex is OperationCanceledException or HttpRequestException)
        {
            // 呼叫端已經放棄（取消在傳輸層可能先變成 HttpRequestException）：當成取消，不是連不上伺服器。
            return ApiResult<T>.FailureResult("已取消。", 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JSException)
        {
            // 連不上伺服器、逾時，或刷新 Token（經 JS 的 Web Locks）時出錯：回失敗結果，畫面顯示提示而不是整頁出錯。
            logger.LogWarning(ex, "API request failed because the server could not be reached. Url={Url}", url);
            return ApiResult<T>.FailureResult(UnreachableMessage, 0);
        }
    }

    private async Task<ApiResult<T>> SendAnonymousAsync<T>(HttpMethod method, string url, object? body, bool probe = false)
    {
        try
        {
            using var request = new HttpRequestMessage(method, url);
            if (probe)
            {
                request.Options.Set(ProbeOption, true);
            }

            if (body is not null)
            {
                request.Content = JsonContent.Create(body);
            }

            using var response = await TrackAsync(request, () => http.SendAsync(request), CancellationToken.None);
            var result = await ReadAsync<T>(response, url);
            Remember(result);
            return result;
        }
        catch (ServerUnreachableException)
        {
            return ApiResult<T>.FailureResult(NotSentMessageForUser, 0);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "Anonymous API request failed because the server could not be reached. Url={Url}", url);
            return ApiResult<T>.FailureResult(UnreachableMessage, 0);
        }
    }

    /// <summary>
    /// 送出請求；拿到 401 時刷新 Token 後重試一次，刷新也失敗就導回登入頁並回 null。
    /// 刷新時被限流或連不上伺服器（含 502／503／504）不是登入失效：不導頁，回一個帶訊息的失敗回應讓呼叫端照一般失敗顯示。
    /// </summary>
    private async Task<HttpResponseMessage?> SendWithRefreshAsync(HttpMethod method, string url, object? body, bool longRunning = false, CancellationToken cancellationToken = default)
    {
        var response = await SendOnceAsync(method, url, body, longRunning, cancellationToken);
        if (response.StatusCode != HttpStatusCode.Unauthorized)
        {
            return response;
        }

        if (!await session.RefreshAsync())
        {
            // 被限流（0.10.5 起）：暫時的，不叫使用者重新登入，回一個 429 讓呼叫端照一般失敗顯示訊息。
            if (session.IsThrottled)
            {
                response.Dispose();
                return new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                {
                    Content = JsonContent.Create(ApiResult<object>.FailureResult(ClientSession.ThrottledMessage, (int)HttpStatusCode.TooManyRequests)),
                };
            }

            // 連不上伺服器（0.10.11 起）：同上，回「連不上」的失敗結果，保留 Token。
            if (session.IsUnreachable)
            {
                response.Dispose();
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    Content = JsonContent.Create(ApiResult<object>.FailureResult(UnreachableMessage, 0)),
                };
            }

            await session.SignInAgainAsync();
            return null;
        }

        return await SendOnceAsync(method, url, body, longRunning, cancellationToken);
    }

    /// <summary>
    /// 401 之後刷新 Token（0.10.45 起，表單與串流兩條路共用）：成功回 null（由呼叫端重送一次）；
    /// 被限流或連不上伺服器不是登入失效，回帶訊息的失敗結果、不導頁；其餘導回登入頁並回「登入已失效」。
    /// </summary>
    private async Task<ApiResult<T>?> RefreshOrFailAsync<T>()
    {
        if (await session.RefreshAsync())
        {
            return null;
        }

        if (session.IsThrottled)
        {
            return ApiResult<T>.FailureResult(ClientSession.ThrottledMessage, (int)HttpStatusCode.TooManyRequests);
        }

        if (session.IsUnreachable)
        {
            return ApiResult<T>.FailureResult(UnreachableMessage, 0);
        }

        await session.SignInAgainAsync();
        return ApiResult<T>.UnauthorizedResult("登入已失效，請重新登入。");
    }

    /// <summary>讀出 <see cref="ApiResult{T}"/>、記下失敗的追蹤碼；403 且被要求先改密碼或設定兩步驟驗證時整頁導過去（0.10.45 起共用）。</summary>
    private async Task<ApiResult<T>> ReadResultAsync<T>(HttpResponseMessage response, string url)
    {
        var result = await ReadAsync<T>(response, url);
        Remember(result);
        if (response.StatusCode == HttpStatusCode.Forbidden)
        {
            RedirectForForcedSetup(result.ErrorCode);
        }

        return result;
    }

    /// <summary>帶目前存取 Token（有的話）與 JSON 內容的請求（0.10.45 起，一般與串流請求共用）。</summary>
    private async Task<HttpRequestMessage> CreateRequestAsync(HttpMethod method, string url, object? body)
    {
        // 先取 Token 再建立請求：取 Token 失敗時沒有建好卻沒人釋放的請求（呼叫端的 using 拿不到它）。
        var accessToken = await session.GetAccessTokenAsync();
        var request = new HttpRequestMessage(method, url);
        if (accessToken is { } token)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return request;
    }

    private static void Remember<T>(ApiResult<T> result)
    {
        if (!result.Success && !string.IsNullOrEmpty(result.TraceId))
        {
            lastFailure = (result.TraceId, result.StatusCode >= 500, Environment.TickCount64);
        }
    }

    private async Task<HttpResponseMessage> SendOnceAsync(HttpMethod method, string url, object? body, bool longRunning = false, CancellationToken cancellationToken = default)
    {
        ThrowIfServerUnreachable(url);
        using var request = await CreateRequestAsync(method, url, body);
        if (!longRunning)
        {
            return await TrackAsync(request, () => http.SendAsync(request, cancellationToken), cancellationToken);
        }

        // 同一個網站、同一個瀏覽器的 fetch，只是逾時較長；第一次用到才建立。
        longRunningHttp ??= new HttpClient { BaseAddress = http.BaseAddress, Timeout = LongRunningTimeout };
        foreach (var header in http.DefaultRequestHeaders)
        {
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        var client = longRunningHttp;
        return await TrackAsync(request, () => client.SendAsync(request, cancellationToken), cancellationToken);
    }

    private async Task<ApiResult<T>> ReadAsync<T>(HttpResponseMessage response, string url)
    {
        try
        {
            if (await response.Content.ReadFromJsonAsync<ApiResult<T>>() is { } result)
            {
                return result;
            }
        }
        catch (JsonException ex)
        {
            // 不是 ApiResult（例如代理伺服器的錯誤頁）：當成一般失敗。
            logger.LogWarning(ex, "API response was not an ApiResult. Url={Url}, Status={Status}", url, (int)response.StatusCode);
        }

        return ApiResult<T>.FailureResult(FallbackMessage((int)response.StatusCode, upload: false), (int)response.StatusCode);
    }

    /// <summary>
    /// 回應不是 <see cref="ApiResult{T}"/> 時（IIS、反向代理的錯誤頁）給使用者看的白話句子（0.10.66 起，可用性報告 P3）：
    /// 畫面上不出現 HTTP 狀態碼，狀態碼只留在呼叫端那筆 Warning 日誌。
    /// <paramref name="upload"/>：帶附件的請求；IIS 擋下過大的請求回的是 404.13，所以上傳時的 404 也當成檔案太大。
    /// </summary>
    internal static string FallbackMessage(int status, bool upload) => status switch
    {
        404 or 413 when upload => "上傳的檔案超過伺服器允許的大小，請縮小檔案或分次上傳；仍無法上傳請聯絡系統管理員。",
        413 => "送出的資料太大，超過伺服器允許的上限。",
        404 => "找不到這個功能，網站可能剛更新，請重新整理頁面後再試。",
        401 or 403 => "沒有權限執行這個動作。",
        408 or 504 => "伺服器回應逾時，請稍後再試。",
        429 => "操作太頻繁，請稍候再試。",
        502 or 503 => "伺服器暫時無法連線，請稍後再試。",
        _ => "伺服器發生錯誤，請稍後再試；若持續發生請聯絡系統管理員。",
    };

    /// <summary>
    /// 被要求先改密碼或設定兩步驟驗證：整頁導到那一頁。⚠️ 已經在那一頁就不導（0.10.8 起那兩頁也在 WASM，再導一次會無限重新載入）。
    /// 帳號沒有主要角色（0.10.8 起，網頁的 Token 才會收到）：登出，與 Server 版相同。
    /// </summary>
    private void RedirectForForcedSetup(string? errorCode)
    {
        var target = errorCode switch
        {
            ApiErrorCodes.PasswordChangeRequired => ClientSession.ChangePasswordPath,
            ApiErrorCodes.TwoFactorSetupRequired => ClientSession.TwoFactorSetupPath,
            _ => null,
        };

        if (target is not null && !session.IsCurrentPage(target))
        {
            session.AllowLeave(); // 換頁攔截放行（0.10.68 起）：被要求先改密碼時不能讓使用者留在原頁
            navigation.NavigateTo(target, forceLoad: true);
        }
        else if (errorCode == ApiErrorCodes.NoPrimaryRole)
        {
            _ = session.LogoutAsync();
        }
    }
}

/// <summary><see cref="ApiClient.DownloadAsync"/> 的結果。</summary>
public sealed record ApiDownload(bool Success, string Message, byte[]? Content, string? FileName, string? ContentType, int StatusCode)
{
    public static ApiDownload Failed(string message, int statusCode) => new(false, message, null, null, null, statusCode);
}

/// <summary>伺服器已確定連不上（0.10.63 起）：<see cref="ApiClient"/> 不送出請求就丟這個，由各入口回 <see cref="ApiClient.NotSentMessage"/>。</summary>
internal sealed class ServerUnreachableException() : HttpRequestException(ApiClient.NotSentMessage);
