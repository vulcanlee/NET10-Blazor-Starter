using System.Text.Json;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace MyProject.Web.Health;

/// <summary>
/// <c>/health/ready</c> 的回應：<c>{"status":"Degraded","checks":{"database":"Healthy",…}}</c>。
/// 這是匿名端點（外部看門狗、負載平衡器在用），只放各項狀態，不放描述、路徑或例外。
/// 狀態碼沿用框架預設：Unhealthy 503，Healthy／Degraded 200。
/// </summary>
public static class ReadinessResponseWriter
{
    public static Task WriteAsync(HttpContext context, HealthReport report)
    {
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";

        var body = new
        {
            status = report.Status.ToString(),
            checks = report.Entries.ToDictionary(x => x.Key, x => x.Value.Status.ToString()),
        };
        return context.Response.WriteAsync(JsonSerializer.Serialize(body));
    }
}
