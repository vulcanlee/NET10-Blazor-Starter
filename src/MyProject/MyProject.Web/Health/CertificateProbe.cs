using System.Collections.Concurrent;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;

namespace MyProject.Web.Health;

/// <summary>
/// 讀網站自己的 HTTPS 憑證（0.10.56 起，系統健康監控的「HTTPS 憑證」）：網站看不到 IIS 綁了哪張憑證，只能連自己的對外網址去讀。
/// 憑證無效（名稱不符、鏈結錯誤）也照樣讀出到期日，交給 <see cref="HostSystemRules.EvaluateCertificate"/> 判定。
/// 每個網址最多 5 秒；讀得到的結果快取 1 小時，連不上的快取 5 分鐘。
/// </summary>
public sealed class CertificateProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan SuccessCacheDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan FailureCacheDuration = TimeSpan.FromMinutes(5);

    private readonly TimeProvider timeProvider;
    private readonly ILogger<CertificateProbe> logger;
    private readonly ConcurrentDictionary<string, (DateTimeOffset At, CertificateCheck Check)> cache = new(StringComparer.OrdinalIgnoreCase);

    public CertificateProbe(TimeProvider timeProvider, ILogger<CertificateProbe> logger)
    {
        this.timeProvider = timeProvider;
        this.logger = logger;
    }

    public async Task<IReadOnlyList<CertificateCheck>> CheckAsync(IEnumerable<Uri> urls, CancellationToken cancellationToken)
    {
        var results = new List<CertificateCheck>();
        foreach (var url in urls)
        {
            results.Add(await CheckOneAsync(url, cancellationToken));
        }

        return results;
    }

    private async Task<CertificateCheck> CheckOneAsync(Uri url, CancellationToken cancellationToken)
    {
        var key = url.GetLeftPart(UriPartial.Authority);
        var now = timeProvider.GetUtcNow();
        if (cache.TryGetValue(key, out var cached)
            && now - cached.At < (cached.Check.Failure is null ? SuccessCacheDuration : FailureCacheDuration))
        {
            return cached.Check;
        }

        var check = await ReadAsync(url, key, cancellationToken);
        cache[key] = (now, check);
        return check;
    }

    private async Task<CertificateCheck> ReadAsync(Uri url, string key, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(Timeout);
        DateTimeOffset? notAfter = null;
        var errors = SslPolicyErrors.None;
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(url.Host, url.Port, budget.Token);
            await using var ssl = new SslStream(client.GetStream(), leaveInnerStreamOpen: false);
            await ssl.AuthenticateAsClientAsync(
                new SslClientAuthenticationOptions
                {
                    TargetHost = url.Host,
                    RemoteCertificateValidationCallback = (_, certificate, _, policyErrors) =>
                    {
                        errors = policyErrors;
                        if (certificate is X509Certificate2 certificate2)
                        {
                            notAfter = new DateTimeOffset(certificate2.NotAfter.ToUniversalTime(), TimeSpan.Zero);
                        }

                        // 只讀憑證、不送任何資料，無效的憑證也接受，才讀得到它的到期日。
                        return true;
                    },
                },
                budget.Token);

            return new CertificateCheck(key, notAfter, errors, notAfter is null ? "伺服器沒有提供憑證。" : null);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException
            || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Health check failed. Check={Check}", "Certificate");
            return new CertificateCheck(key, null, SslPolicyErrors.None, ex is OperationCanceledException ? "連線逾時。" : "連不上。");
        }
    }
}
