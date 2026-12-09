namespace MyProject.Web.Health;

/// <summary>
/// 目錄可寫入探測：實際寫入並刪除一個暫存檔。健康頁（<see cref="SystemHealthService"/>）與
/// <c>/health/ready</c> 的日誌檢查（<see cref="LogDirectoryHealthCheck"/>）共用這一份。
/// </summary>
internal static class DirectoryProbe
{
    public static bool IsWritable(string directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            return false;
        }

        try
        {
            var testFile = Path.Combine(directoryPath, $".health-write-{Guid.NewGuid():N}.tmp");
            File.WriteAllText(testFile, "ok");
            File.Delete(testFile);
            return true;
        }
        catch
        {
            return false;
        }
    }
}
