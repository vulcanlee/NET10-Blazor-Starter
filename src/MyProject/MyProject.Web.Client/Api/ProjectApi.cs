using System.Text.Json;
using MyProject.Dtos.Commons;
using MyProject.Dtos.Models;
using MyProject.Models.Systems;
using MyProject.Web.Client.Commons;

namespace MyProject.Web.Client.Api;

/// <summary>
/// 專案的 API 用戶端（0.10.3 起，WASM 版專案頁）：固定端點見 <see cref="CrudApi{TDto, TSearch}"/>，
/// 另有表單選項、帶附件的存檔（multipart，檔案由瀏覽器直接送出）與附件下載（一次性票證）。
/// </summary>
public sealed class ProjectApi : CrudApi<ProjectDto, ProjectSearchRequestDto>
{
    private readonly BrowserFiles files;

    public ProjectApi(ApiClient api, BrowserFiles files)
        : base(api, "Project")
    {
        this.files = files;
    }

    /// <summary>工具列過濾與表單的選項、預設團隊、附件限制。</summary>
    public Task<ApiResult<ProjectFormOptionsDto>> OptionsAsync() => Api.GetAsync<ProjectFormOptionsDto>($"{BaseUrl}/options");

    /// <summary>
    /// 新增或修改，連同新附件與要移除的附件一次送出（與 Server 版同一條路：伺服器在同一次存檔裡處理資料與附件）。
    /// <paramref name="fileIds"/> 是 <see cref="BrowserFiles.CaptureAsync"/> 回傳的 id。
    /// 回傳存好的那一筆的 Id（新增時是伺服器給的新 Id），用來在清單上標示剛存的那一列（<c>FormSaveFeedback</c>，0.10.62 起）。
    /// <paramref name="onUploadProgress"/>（0.10.65 起）：上傳期間的（已上傳, 總位元組），給對話窗顯示進度。
    /// </summary>
    public async Task<(VerifyRecordResult Result, int SavedId)> SaveAsync(ProjectCreateUpdateDto dto, bool isNew, IEnumerable<string> fileIds, IEnumerable<int> removedFileIds,
        Action<long, long>? onUploadProgress = null)
    {
        var url = isNew ? BaseUrl : $"{BaseUrl}/{dto.Id}";
        var method = isNew ? "POST" : "PUT";
        var data = JsonSerializer.Serialize(dto, JsonSerializerOptions.Web);
        var ids = fileIds.ToList();
        var removed = removedFileIds.ToList();
        if (!isNew)
        {
            return ((await Api.SendFormAsync<object>(url, token => files.SendAsync(method, url, token, data, ids, removed, onUploadProgress))).ToVerify(), dto.Id ?? 0);
        }

        var created = await Api.SendFormAsync<ProjectDto>(url, token => files.SendAsync(method, url, token, data, ids, removed, onUploadProgress));
        return (created.ToVerify(), created.Success ? created.Data?.Id ?? 0 : 0);
    }

    /// <summary>下載附件：先申請一次性票證，再讓瀏覽器原生下載（大檔不經過 WASM 記憶體；見 <see cref="TicketDownload"/>）。</summary>
    public Task<VerifyRecordResult> DownloadFileAsync(int fileId) => Api.DownloadByTicketAsync(files, $"{BaseUrl}/files/{fileId}/ticket");
}
