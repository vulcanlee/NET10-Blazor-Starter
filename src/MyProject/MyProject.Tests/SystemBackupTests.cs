using System.IO.Compression;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MyProject.AccessDatas;
using MyProject.AccessDatas.Models;
using MyProject.Business.Helpers;
using MyProject.Business.Services.Other;
using MyProject.Models.Systems;
using MyProject.Web.Backup;
using MyProject.Web.Configuration;
using MyProject.Web.Configuration.Validation;
using MyProject.Web.Scheduling;
using MyProject.Web.Scheduling.Jobs;

namespace MyProject.Tests;

/// <summary>
/// 系統備份（0.9.99 起）：快照一致、內容正確、失敗與取消不留殘檔、成功後才刪舊備份、備份目錄不可與資料目錄重疊。
/// 下載（0.10.6 起改用一次性票證、只限管理員）見 <see cref="MaintenanceApiTests"/>。
/// </summary>
public sealed class SystemBackupTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "MyProjectBackupTests", Guid.NewGuid().ToString("N"));
    private readonly SystemSettings settings;
    private readonly string databaseFile;

    public SystemBackupTests()
    {
        settings = new SystemSettings();
        settings.SystemInformation.SystemVersion = "0.9.99 (2026/10/04)";
        var paths = settings.ExternalFileSystem;
        paths.DataRootPath = root;
        paths.DatabasePath = Dir("DB");
        paths.ProjectFilePath = Dir("ProjectFile");
        paths.ExceptionPath = Dir("Exception");
        paths.TokenUsagePath = Dir("TokenUsage");
        paths.AiCallLogPath = Dir("AiCallLog");
        paths.AuditContentPath = Dir("AuditContent");
        paths.DataProtectionKeyPath = Dir("Keys");
        paths.BackupPath = Path.Combine(root, "Backup");
        paths.AuditKeyPath = Dir("AuditKey");
        databaseFile = Path.Combine(paths.DatabasePath, "BackendDB.db");

        using (var context = NewContext())
        {
            context.Database.Migrate();
            context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        File.WriteAllText(Path.Combine(paths.ProjectFilePath, "a.txt"), "attachment");
        Directory.CreateDirectory(Path.Combine(paths.ProjectFilePath, "2026", "10"));
        File.WriteAllText(Path.Combine(paths.ProjectFilePath, "2026", "10", "b.pdf"), "nested attachment");
        File.WriteAllText(Path.Combine(paths.ExceptionPath, "stack.txt"), "stack");
        File.WriteAllText(Path.Combine(paths.TokenUsagePath, "usage.json"), "{}");
        File.WriteAllText(Path.Combine(paths.DataProtectionKeyPath, "key-1.xml"), "<key/>");
        File.WriteAllText(Path.Combine(paths.AiCallLogPath, "call.json"), "secret prompt");
        File.WriteAllText(Path.Combine(paths.AuditKeyPath, "audit-hmac.key"), "secret key");
        Directory.CreateDirectory(Path.Combine(paths.AuditContentPath, "202610"));
        File.WriteAllText(Path.Combine(paths.AuditContentPath, "202610", "diff.txt"), "Name: A → B");
    }

    // ---------- 備份內容 ----------

    [Fact]
    public async Task Backup_ShouldSnapshotTheDatabaseWhileItIsBeingWritten_AndPackTheSelectedFolders()
    {
        InsertAuditRows(50);
        using var stop = new CancellationTokenSource();
        var writer = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                InsertAuditRows(1);
                await Task.Delay(5);
            }
        });

        var result = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);
        await stop.CancelAsync();
        await writer;

        Assert.True(result.Success, result.Message);
        var zipPath = Path.Combine(settings.ExternalFileSystem.BackupPath, result.FileName!);
        var extracted = Extract(zipPath);
        var manifest = ReadManifest(extracted);

        Assert.Equal(BackupManifest.CurrentFormatVersion, manifest.FormatVersion);
        Assert.Equal("0.9.99 (2026/10/04)", manifest.SystemVersion);
        Assert.Equal(JobRunTriggers.Manual, manifest.Trigger);
        Assert.False(string.IsNullOrEmpty(manifest.LastMigration));
        var snapshot = Path.Combine(extracted, "db", "BackendDB.db");
        Assert.Equal(manifest.DatabaseSha256, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(snapshot))));
        Assert.Equal("ok", Scalar(snapshot, "PRAGMA quick_check"));
        Assert.True(Convert.ToInt32(Scalar(snapshot, "SELECT COUNT(*) FROM AuditLog")) >= 50);

        // 0.10.58 起（格式 2）：整個資料根目錄放 root/，資料目錄都在根目錄底下，所以只有一個資料夾。
        Assert.Equal(["DataRootPath"], manifest.Folders.Select(x => x.SettingKey));
        Assert.True(File.Exists(Path.Combine(extracted, "root", "ProjectFile", "2026", "10", "b.pdf")));
        Assert.True(File.Exists(Path.Combine(extracted, "root", "Keys", "key-1.xml")));
        Assert.True(File.Exists(Path.Combine(extracted, "root", "AuditContent", "202610", "diff.txt")));
        Assert.Equal("secret prompt", File.ReadAllText(Path.Combine(extracted, "root", "AiCallLog", "call.json")));
        // 資料庫原檔與 -wal、-shm 不打包（改放快照）。
        Assert.False(Directory.Exists(Path.Combine(extracted, "root", "DB")));
        // 稽核防竄改金鑰刻意不進備份（0.9.175 起）：和資料庫放在一起，拿到備份的人就能重算簽章。
        Assert.Empty(Directory.EnumerateFiles(extracted, "audit-hmac.key", SearchOption.AllDirectories));
        Assert.False(Directory.Exists(Path.Combine(extracted, "root", "Backup")), "備份目錄本身不可以打包進去。");
        AssertNoLeftovers();
    }

    [Fact]
    public async Task Backup_ShouldIncludeEverythingUnderTheDataRoot_ButNotBackupAuditKeyOrRawDatabaseFiles()
    {
        File.WriteAllText(Path.Combine(root, "readme.txt"), "root file");
        Directory.CreateDirectory(Path.Combine(root, "Mails", "2026"));
        File.WriteAllText(Path.Combine(root, "Mails", "2026", "a.eml"), "mail");
        File.WriteAllText(Path.Combine(Dir("Download"), "export.xlsx"), "temp download");
        File.WriteAllText(Path.Combine(Dir("Upload"), "upload.tmp"), "temp upload");
        File.WriteAllText(Path.Combine(Dir("AiAgentConversation"), "conversation.json"), "conversation");
        File.WriteAllText(Path.Combine(settings.ExternalFileSystem.DatabasePath, "notes.txt"), "other file in DB folder");
        File.WriteAllText(databaseFile + ".job-SystemBackup.lock", string.Empty);
        Directory.CreateDirectory(settings.ExternalFileSystem.BackupPath);
        File.WriteAllText(Path.Combine(settings.ExternalFileSystem.BackupPath, "backup-20261001-020000.zip"), "old backup");

        var result = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        var extracted = Extract(Path.Combine(settings.ExternalFileSystem.BackupPath, result.FileName!));
        var entries = Directory.EnumerateFiles(Path.Combine(extracted, "root"), "*", SearchOption.AllDirectories)
            .Select(x => Path.GetRelativePath(Path.Combine(extracted, "root"), x).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);
        Assert.Contains("readme.txt", entries);
        Assert.Contains("Mails/2026/a.eml", entries);
        Assert.Contains("Download/export.xlsx", entries);
        Assert.Contains("Upload/upload.tmp", entries);
        Assert.Contains("AiAgentConversation/conversation.json", entries);
        Assert.Contains("DB/notes.txt", entries);
        Assert.DoesNotContain(entries, x => x.StartsWith("Backup/", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, x => x.StartsWith("AuditKey/", StringComparison.Ordinal));
        Assert.DoesNotContain(entries, x => x.StartsWith("DB/BackendDB.db", StringComparison.Ordinal));
        var manifest = ReadManifest(extracted);
        Assert.Equal(entries.Count, manifest.Folders.Single().FileCount);
        Assert.Equal(0, result.MissingFileCount);
    }

    [Fact]
    public async Task DataFolderOutsideTheRoot_ShouldBePackedSeparately()
    {
        var outside = Path.Combine(Path.GetTempPath(), "MyProjectBackupTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(outside, "2026"));
        File.WriteAllText(Path.Combine(outside, "2026", "big.bin"), "outside attachment");
        settings.ExternalFileSystem.ProjectFilePath = outside;
        try
        {
            var result = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);

            Assert.True(result.Success, result.Message);
            var extracted = Extract(Path.Combine(settings.ExternalFileSystem.BackupPath, result.FileName!));
            var manifest = ReadManifest(extracted);
            Assert.Equal(["DataRootPath", "ProjectFilePath"], manifest.Folders.Select(x => x.SettingKey));
            Assert.Equal("external/ProjectFilePath", manifest.Folders[1].Entry);
            Assert.Equal("outside attachment", File.ReadAllText(Path.Combine(extracted, "external", "ProjectFilePath", "2026", "big.bin")));
            var verified = await NewVerifier().VerifyAsync(new BackupFileInfo(result.FileName!, result.SizeBytes, DateTime.Now, null), CancellationToken.None);
            Assert.Equal(BackupVerificationOutcomes.Passed, verified.Outcome);
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void RelativePathLeavingTheRoot_ShouldBeResolvedOutside_AndPackedSeparately()
    {
        // 0.10.59 起允許 ..\X：照一般路徑規則換算，落在根目錄外就是根目錄外的資料目錄（使用者 2026/12/11 決定）。
        var paths = new ExternalFileSystem
        {
            DataRootPath = @"C:\Data\App",
            DatabasePath = "DB",
            ProjectFilePath = @"..\Files",
            BackupPath = "Backup",
        };

        paths.ResolveRelativePaths();
        var folders = SystemBackupService.SelectFolders(paths);

        Assert.Equal(@"C:\Data\Files", paths.ProjectFilePath);
        Assert.Equal(["root", "external/ProjectFilePath"], folders.Select(x => x.Entry));
    }

    [Fact]
    public async Task FileThatCannotBeOpened_ShouldBeCountedAsMissing_NotFailTheBackup()
    {
        var locked = Path.Combine(settings.ExternalFileSystem.ExceptionPath, "locked.txt");
        File.WriteAllText(locked, "in use");
        using var holder = new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        var result = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal(1, result.MissingFileCount);
        var manifest = ReadManifest(Extract(Path.Combine(settings.ExternalFileSystem.BackupPath, result.FileName!)));
        Assert.Contains("root/Exception/locked.txt", manifest.MissingFiles);
    }

    [Fact]
    public async Task Cancellation_ShouldLeaveNoPartialFiles()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => NewService().CreateAsync(JobRunTriggers.Manual, cancelled.Token));

        Assert.Empty(new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance).List());
        AssertNoLeftovers();
    }

    [Fact]
    public async Task CancellationWhilePacking_ShouldDeleteThePartialZip()
    {
        using var cancel = new CancellationTokenSource();
        var service = NewService();
        service.EntryAdded = _ => cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.CreateAsync(JobRunTriggers.Manual, cancel.Token));

        Assert.Empty(Directory.EnumerateFiles(settings.ExternalFileSystem.BackupPath, "backup-*"));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task NotEnoughDiskSpace_ShouldFailBeforeWritingAnything()
    {
        var service = NewService();
        service.FreeSpaceProbe = _ => 1;

        var result = await service.CreateAsync(JobRunTriggers.Manual, CancellationToken.None);

        Assert.False(result.Success);
        Assert.Contains("可用空間不足", result.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(settings.ExternalFileSystem.BackupPath, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task LeftoversFromAnInterruptedRun_ShouldBeCleanedByTheNextBackup()
    {
        var backupRoot = settings.ExternalFileSystem.BackupPath;
        Directory.CreateDirectory(Path.Combine(backupRoot, BackupStore.WorkDirectoryName, "old-run"));
        File.WriteAllText(Path.Combine(backupRoot, BackupStore.WorkDirectoryName, "old-run", "BackendDB.db"), "half");
        File.WriteAllText(Path.Combine(backupRoot, "backup-20260101-000000.zip" + BackupStore.PartialExtension), "half");

        var result = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        AssertNoLeftovers();
    }

    // ---------- 檔案清單 ----------

    [Theory]
    [InlineData("backup-20261004-020000.zip", true)]
    [InlineData("backup-20261004-020000-2.zip", true)]
    [InlineData("../backup-20261004-020000.zip", false)]
    [InlineData("..\\backup-20261004-020000.zip", false)]
    [InlineData("sub/backup-20261004-020000.zip", false)]
    [InlineData("backup-20261004-020000.zip.partial", false)]
    [InlineData("backup-20261004.zip", false)]
    [InlineData("BackendDB.db", false)]
    [InlineData("", false)]
    public void TryResolveFullPath_ShouldOnlyAcceptBackupFileNamesInTheRoot(string fileName, bool accepted)
    {
        var store = new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance);
        var path = store.TryResolveFullPath(fileName);

        Assert.Equal(accepted, path is not null);
        if (path is not null)
        {
            Assert.Equal(Path.GetFullPath(settings.ExternalFileSystem.BackupPath), Path.GetDirectoryName(path));
        }
    }

    [Fact]
    public void Prune_ShouldKeepTheNewestBackups_IncludingSameSecondSequences()
    {
        var store = new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance);
        var names = new[] { "backup-20261001-020000.zip", "backup-20261002-020000.zip", "backup-20261002-020000-2.zip", "backup-20261002-020000-10.zip", "backup-20261003-020000.zip" };
        Directory.CreateDirectory(settings.ExternalFileSystem.BackupPath);
        foreach (var name in names)
        {
            File.WriteAllText(Path.Combine(settings.ExternalFileSystem.BackupPath, name), name);
        }

        Assert.Empty(store.Prune(0));
        var deleted = store.Prune(3);

        // 同一秒的序號要以數字比較：-10 比 -2 新，-2 比沒有序號的新。
        Assert.Equal(new[] { "backup-20261002-020000.zip", "backup-20261001-020000.zip" }, deleted);
        Assert.Equal(new[] { "backup-20261003-020000.zip", "backup-20261002-020000-10.zip", "backup-20261002-020000-2.zip" }, store.List().Select(x => x.FileName));
    }

    [Fact]
    public void NewFileName_ShouldNotCollideWithinTheSameSecond()
    {
        var store = new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance);
        Directory.CreateDirectory(settings.ExternalFileSystem.BackupPath);
        var at = new DateTime(2026, 10, 4, 2, 0, 0);
        File.WriteAllText(Path.Combine(settings.ExternalFileSystem.BackupPath, store.NewFileName(at)), "1");

        Assert.Equal("backup-20261004-020000-2.zip", store.NewFileName(at));
    }

    // ---------- 作業 ----------

    [Fact]
    public async Task Job_ShouldOnlyPruneAfterASuccessfulBackup()
    {
        var backupRoot = settings.ExternalFileSystem.BackupPath;
        Directory.CreateDirectory(backupRoot);
        foreach (var day in new[] { "01", "02", "03" })
        {
            File.WriteAllText(Path.Combine(backupRoot, $"backup-202610{day}-020000.zip"), "old");
        }

        var audit = new RecordingAudit();
        var failing = NewService();
        failing.FreeSpaceProbe = _ => 1;
        var failed = await NewJob(failing, new BackupSettings { KeepCount = 1 }, audit).ExecuteAsync(Context(), CancellationToken.None);

        Assert.False(failed.Succeeded);
        Assert.Equal(3, Directory.EnumerateFiles(backupRoot, "backup-*.zip").Count());
        Assert.Empty(audit.Actions);

        var succeeded = await NewJob(NewService(), new BackupSettings { KeepCount = 1 }, audit).ExecuteAsync(Context(), CancellationToken.None);

        Assert.True(succeeded.Succeeded, succeeded.Message);
        Assert.Single(Directory.EnumerateFiles(backupRoot, "backup-*.zip"));
        Assert.Equal(new[] { AuditActions.Backup.Create, AuditActions.Backup.AutoPurge }, audit.Actions);
    }

    // ---------- 備份目錄的位置 ----------

    public static TheoryData<string> OtherPathKeys =>
    [
        nameof(ExternalFileSystem.DatabasePath), nameof(ExternalFileSystem.DownloadPath), nameof(ExternalFileSystem.UploadPath),
        nameof(ExternalFileSystem.ProjectFilePath), nameof(ExternalFileSystem.ExceptionPath), nameof(ExternalFileSystem.TokenUsagePath),
        nameof(ExternalFileSystem.AiCallLogPath), nameof(ExternalFileSystem.AiAgentConversationPath), nameof(ExternalFileSystem.AuditContentPath),
        nameof(ExternalFileSystem.DataProtectionKeyPath), nameof(ExternalFileSystem.AuditKeyPath),
    ];

    [Theory]
    [MemberData(nameof(OtherPathKeys))]
    public void BackupPath_InsideAnotherDataPath_ShouldFailValidation(string key)
    {
        var paths = ValidPaths();
        paths.BackupPath = Path.Combine(GetPath(paths, key).ToUpperInvariant(), "backup");
        AssertBackupPathInvalid(paths);
    }

    [Theory]
    [MemberData(nameof(OtherPathKeys))]
    public void BackupPath_ContainingOrEqualToAnotherDataPath_ShouldFailValidation(string key)
    {
        var paths = ValidPaths();
        paths.BackupPath = GetPath(paths, key) + Path.DirectorySeparatorChar;
        AssertBackupPathInvalid(paths);

        paths.BackupPath = Path.GetDirectoryName(GetPath(paths, key))!;
        AssertBackupPathInvalid(paths);
    }

    [Fact]
    public void BackupPath_NextToADataPathWithASharedPrefix_ShouldPass()
    {
        var paths = ValidPaths();
        paths.BackupPath = paths.DownloadPath + "Backup";
        var result = new SystemSettingsValidator().Validate(null, WithName(paths));
        Assert.True(result.Succeeded, string.Join(" | ", result.Failures ?? []));
    }

    [Fact]
    public void DataRootPath_ContainingTheOtherDataPaths_ShouldPass()
    {
        // 資料根目錄（0.10.58 起）本來就包含其他資料目錄，不算重疊；BackupPath、AuditKeyPath 在它底下也可以（備份時排除）。
        var paths = ValidPaths();
        paths.BackupPath = @"C:\data\app\Backup";
        paths.AuditKeyPath = @"C:\data\app\AuditKey";
        var result = new SystemSettingsValidator().Validate(null, WithName(paths));
        Assert.True(result.Succeeded, string.Join(" | ", result.Failures ?? []));
    }

    [Theory]
    [InlineData("")]
    [InlineData(@"data\app")]
    [InlineData(@"C:\")]
    [InlineData(@"D:\backup\app\root")]
    [InlineData(@"D:\secrets\AuditKey")]
    public void DataRootPath_MissingRelativeDriveRootOrInsideAnExcludedFolder_ShouldFailValidation(string value)
    {
        var paths = ValidPaths();
        paths.DataRootPath = value;
        var result = new SystemSettingsValidator().Validate(null, WithName(paths));
        Assert.True(result.Failed, $"DataRootPath={value} 應該被擋下。");
        Assert.Contains(result.Failures!, x => x.StartsWith("SystemSettings:ExternalFileSystem:DataRootPath", StringComparison.Ordinal));
    }

    [Fact]
    public void DataRootPath_InsideTheSiteDirectory_ShouldFailValidation()
    {
        var paths = ValidPaths();
        paths.DataRootPath = Path.Combine(AppContext.BaseDirectory, "data");
        var result = new SystemSettingsValidator().Validate(null, WithName(paths));
        Assert.Contains(result.Failures!, x => x.StartsWith("SystemSettings:ExternalFileSystem:DataRootPath", StringComparison.Ordinal));
    }

    [Fact]
    public void BackupPath_InsideTheSiteDirectory_ShouldFailValidation()
    {
        var paths = ValidPaths();
        paths.BackupPath = Path.Combine(AppContext.BaseDirectory, "backups");
        AssertBackupPathInvalid(paths);
    }

    // ---------- 備份可還原驗證（0.10.41 起，系統巡檢週報與月報） ----------

    [Fact]
    public async Task Verify_AGoodBackup_PassesEveryCheck_AndLeavesNoTempFiles()
    {
        var backup = await CreateBackupAsync();

        var result = await NewVerifier().VerifyAsync(backup, CancellationToken.None);

        Assert.Equal(BackupVerificationOutcomes.Passed, result.Outcome);
        Assert.Equal(
            ["壓縮檔可以開啟", "每個檔案都能解壓縮", "檔案數量相符", "資料庫雜湊相符", "資料庫完整性檢查", "資料庫可以開啟並讀取"],
            result.Checks.Select(x => x.Name));
        Assert.All(result.Checks, x => Assert.True(x.Passed, x.Detail));
        Assert.True(result.DatabaseBytes > 0);
        Assert.Equal(7, result.FileCount); // 0.10.58 起整個資料根目錄（含 AI 對話紀錄）
        Assert.DoesNotContain(result.Checks, x => x.Detail.Contains(root, StringComparison.OrdinalIgnoreCase));
        AssertNoLeftovers();
    }

    [Fact]
    public async Task Verify_CorruptedBytes_Fails()
    {
        var backup = await CreateBackupAsync();
        var path = Path.Combine(settings.ExternalFileSystem.BackupPath, backup.FileName);
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite))
        {
            // 資料庫是第一個、也是最大的項目：從檔頭後面一點開始蓋掉一段壓縮資料。
            stream.Position = 200;
            stream.Write(Enumerable.Repeat((byte)0x5A, 512).ToArray());
        }

        var result = await NewVerifier().VerifyAsync(backup, CancellationToken.None);

        Assert.Equal(BackupVerificationOutcomes.Failed, result.Outcome);
        Assert.Contains(result.Checks, x => !x.Passed);
        AssertNoLeftovers();
    }

    [Fact]
    public async Task Verify_ManifestHashOrFileCountMismatch_Fails()
    {
        var hashBackup = await CreateBackupAsync();
        RewriteManifest(hashBackup, manifest => manifest.DatabaseSha256 = new string('0', 64));
        var hash = await NewVerifier().VerifyAsync(hashBackup, CancellationToken.None);

        var countBackup = await CreateBackupAsync();
        RewriteManifest(countBackup, manifest => manifest.Folders[0].FileCount += 3);
        var count = await NewVerifier().VerifyAsync(countBackup, CancellationToken.None);

        Assert.Equal(BackupVerificationOutcomes.Failed, hash.Outcome);
        Assert.False(hash.Checks.Single(x => x.Name == "資料庫雜湊相符").Passed);
        Assert.Equal(BackupVerificationOutcomes.Failed, count.Outcome);
        Assert.False(count.Checks.Single(x => x.Name == "檔案數量相符").Passed);
    }

    [Fact]
    public async Task Verify_NotEnoughSpaceOrTheFileIsGone_IsUnverifiable_NotFailed()
    {
        var backup = await CreateBackupAsync();
        var verifier = NewVerifier();
        verifier.FreeSpaceProbe = _ => 1;
        var noSpace = await verifier.VerifyAsync(backup, CancellationToken.None);

        File.Delete(Path.Combine(settings.ExternalFileSystem.BackupPath, backup.FileName));
        var gone = await NewVerifier().VerifyAsync(backup, CancellationToken.None);

        Assert.Equal(BackupVerificationOutcomes.Unverifiable, noSpace.Outcome);
        Assert.Contains("空間不夠", noSpace.Checks[^1].Detail, StringComparison.Ordinal);
        Assert.Equal(BackupVerificationOutcomes.Unverifiable, gone.Outcome);
        AssertNoLeftovers();
    }

    [Fact]
    public async Task Verify_NotAZip_Fails()
    {
        var backupRoot = settings.ExternalFileSystem.BackupPath;
        Directory.CreateDirectory(backupRoot);
        var name = "backup-20261116-020000.zip";
        await File.WriteAllTextAsync(Path.Combine(backupRoot, name), "not a zip");

        var result = await NewVerifier().VerifyAsync(new BackupFileInfo(name, 9, new DateTime(2026, 11, 16, 2, 0, 0), null), CancellationToken.None);

        Assert.Equal(BackupVerificationOutcomes.Failed, result.Outcome);
        Assert.Equal("壓縮檔可以開啟", Assert.Single(result.Checks).Name);
    }

    private async Task<BackupFileInfo> CreateBackupAsync()
    {
        var created = await NewService().CreateAsync(JobRunTriggers.Manual, CancellationToken.None);
        Assert.True(created.Success, created.Message);
        return new BackupFileInfo(created.FileName!, created.SizeBytes, DateTime.Now, null);
    }

    private void RewriteManifest(BackupFileInfo backup, Action<BackupManifest> change)
    {
        using var zip = ZipFile.Open(Path.Combine(settings.ExternalFileSystem.BackupPath, backup.FileName), ZipArchiveMode.Update);
        var entry = zip.GetEntry(BackupStore.ManifestEntryName)!;
        BackupManifest manifest;
        using (var stream = entry.Open())
        {
            manifest = JsonSerializer.Deserialize<BackupManifest>(stream, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        }

        change(manifest);
        entry.Delete();
        using var target = zip.CreateEntry(BackupStore.ManifestEntryName).Open();
        JsonSerializer.Serialize(target, manifest, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    }

    private BackupVerifier NewVerifier()
        => new(new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance), NullLogger<BackupVerifier>.Instance);

    // ---------- 測試工具 ----------

    private string Dir(string name)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private BackendDBContext NewContext()
        => new(new DbContextOptionsBuilder<BackendDBContext>().UseSqlite($"Data Source={databaseFile}").Options);

    private void InsertAuditRows(int count)
    {
        using var context = NewContext();
        for (var i = 0; i < count; i++)
        {
            context.AuditLog.Add(new AuditLog { Action = "Test.Row", OccurredAt = DateTime.UtcNow, Success = true });
        }

        context.SaveChanges();
    }

    private SystemBackupService NewService()
        => new(
            Options.Create(settings),
            new FileDbContextFactory(databaseFile),
            new SystemIdentity(new StaticOptionsMonitor<SystemSettings>(settings)),
            new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance),
            TimeProvider.System,
            NullLogger<SystemBackupService>.Instance);

    private SystemBackupJob NewJob(SystemBackupService service, BackupSettings backup, RecordingAudit audit)
        => new(service, new BackupStore(Options.Create(settings), NullLogger<BackupStore>.Instance), audit,
            new StaticOptionsMonitor<BackupSettings>(backup), NullLogger<SystemBackupJob>.Instance);

    private static ScheduledJobContext Context() => new(1, JobRunTriggers.Schedule, DateTime.UtcNow, null);

    private string Extract(string zipPath)
    {
        var target = Path.Combine(root, "extract-" + Guid.NewGuid().ToString("N"));
        ZipFile.ExtractToDirectory(zipPath, target);
        return target;
    }

    private static BackupManifest ReadManifest(string extracted)
        => JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(Path.Combine(extracted, "manifest.json")), new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

    private static string? Scalar(string file, string sql)
    {
        using var connection = new SqliteConnection($"Data Source={file};Pooling=False;Mode=ReadOnly");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(command.ExecuteScalar());
    }

    private void AssertNoLeftovers()
    {
        var backupRoot = settings.ExternalFileSystem.BackupPath;
        Assert.Empty(Directory.EnumerateFiles(backupRoot, "*" + BackupStore.PartialExtension));
        var work = Path.Combine(backupRoot, BackupStore.WorkDirectoryName);
        Assert.True(!Directory.Exists(work) || !Directory.EnumerateFileSystemEntries(work).Any(), "暫存目錄沒有清乾淨。");
    }

    private static ExternalFileSystem ValidPaths() => new()
    {
        DataRootPath = @"C:\data\app",
        DatabasePath = @"C:\data\app\DB",
        DownloadPath = @"C:\data\app\Download",
        UploadPath = @"C:\data\app\Upload",
        ProjectFilePath = @"C:\data\app\ProjectFile",
        ExceptionPath = @"C:\data\app\Exception",
        TokenUsagePath = @"C:\data\app\TokenUsage",
        AiCallLogPath = @"C:\data\app\AiCallLog",
        AiAgentConversationPath = @"C:\data\app\AiAgentConversation",
        AuditContentPath = @"C:\data\app\AuditContent",
        DataProtectionKeyPath = @"C:\data\app\Keys",
        BackupPath = @"D:\backup\app",
        AuditKeyPath = @"D:\secrets\AuditKey",
    };

    private static string GetPath(ExternalFileSystem paths, string key)
        => (string)typeof(ExternalFileSystem).GetProperty(key)!.GetValue(paths)!;

    private static SystemSettings WithName(ExternalFileSystem paths)
    {
        var value = new SystemSettings { ExternalFileSystem = paths };
        value.SystemInformation.SystemName = "測試";
        return value;
    }

    private static void AssertBackupPathInvalid(ExternalFileSystem paths)
    {
        var result = new SystemSettingsValidator().Validate(null, WithName(paths));
        Assert.True(result.Failed, $"BackupPath={paths.BackupPath} 應該被擋下。");
        Assert.Contains(result.Failures!, x => x.StartsWith("SystemSettings:ExternalFileSystem:BackupPath", StringComparison.Ordinal));
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
            // 檔案控制代碼偶爾晚一點才釋放；暫存目錄留著無害。
        }
    }

    private sealed class FileDbContextFactory(string file) : IDbContextFactory<BackendDBContext>
    {
        public BackendDBContext CreateDbContext()
            => new(new DbContextOptionsBuilder<BackendDBContext>().UseSqlite($"Data Source={file}").Options);
    }

    private sealed class RecordingAudit : IAuditLogService
    {
        public List<string> Actions { get; } = [];

        public Task WriteAsync(string action, bool success = true, int? actorUserId = null, string? actorAccount = null,
            string? targetType = null, string? targetId = null, string? detail = null, string? content = null)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }
    }
}
