using LocalShareBackup.Models;

namespace LocalShareBackup.Services;

public sealed class FileSystemBackupRunner : IBackupRunner
{
    private const int RetryCount = 3;
    private const int BufferSize = 1024 * 1024;

    public Task<BackupRun> RunAsync(
        BackupJob job,
        BackupRunControl control,
        IProgress<BackupProgress>? progress,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Run(job, control, progress, cancellationToken), CancellationToken.None);

    private static BackupRun Run(
        BackupJob job,
        BackupRunControl control,
        IProgress<BackupProgress>? progress,
        CancellationToken externalToken)
    {
        using var linkedCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            control.CancellationToken,
            externalToken);
        var token = linkedCancellation.Token;
        var startedAt = DateTime.Now;
        var errors = new List<string>();
        var copiedFiles = 0;
        long copiedBytes = 0;
        string snapshotPath = string.Empty;
        using var logger = new BackupRunLogger(job.Id, startedAt);

        try
        {
            logger.Write("INFO", $"백업 시작: {job.Name}");
            var source = Path.GetFullPath(job.SourcePath);
            var share = Path.GetFullPath(job.SharePath);
            logger.Write("INFO", $"원본: {source}");
            logger.Write("INFO", $"공유 대상: {share}");
            if (!Directory.Exists(ToIoPath(source)))
                throw new DirectoryNotFoundException($"원본 폴더를 찾을 수 없습니다: {source}");

            var jobFolder = Path.Combine(share, SanitizeFolderName(job.Name));
            var dateFolder = Path.Combine(jobFolder, startedAt.ToString("yyyy-MM-dd"));
            Directory.CreateDirectory(ToIoPath(dateFolder));
            snapshotPath = CreateUniqueSnapshotFolder(dateFolder, startedAt);
            Directory.CreateDirectory(ToIoPath(snapshotPath));
            logger.Write("INFO", $"백업 폴더: {snapshotPath}");

            var (directories, files) = EnumerateSource(source, errors, token);
            var totalBytes = GetTotalBytes(files, errors);
            foreach (var error in errors)
                logger.Write("WARN", error);
            logger.Write("INFO", $"파일 검색 완료: {files.Count:N0}개 파일, {totalBytes:N0}바이트");
            progress?.Report(new BackupProgress(
                "파일 검색 완료", 0, files.Count, errors.Count, 0, "백업 준비 완료", totalBytes, 0,
                $"전체 {files.Count:N0}개 파일 검색 완료 ({totalBytes:N0}바이트)"));
            foreach (var directory in directories)
            {
                token.ThrowIfCancellationRequested();
                var relativeDirectory = Path.GetRelativePath(source, directory);
                Directory.CreateDirectory(ToIoPath(Path.Combine(snapshotPath, relativeDirectory)));
            }

            for (var index = 0; index < files.Count; index++)
            {
                control.WaitIfPaused(token);
                token.ThrowIfCancellationRequested();
                var sourceFile = files[index];
                var relativePath = Path.GetRelativePath(source, sourceFile);
                var targetFile = Path.Combine(snapshotPath, relativePath);
                Directory.CreateDirectory(ToIoPath(Path.GetDirectoryName(targetFile)!));
                logger.Write("INFO", $"파일 복사 시작: {relativePath}");
                var lastProgressAt = Environment.TickCount64;

                var copied = false;
                for (var attempt = 1; attempt <= RetryCount; attempt++)
                {
                    token.ThrowIfCancellationRequested();
                    try
                    {
                        var bytes = CopyFile(sourceFile, targetFile, token, currentBytes =>
                        {
                            var now = Environment.TickCount64;
                            if (now - lastProgressAt < 100 && currentBytes > 0)
                                return;
                            lastProgressAt = now;
                            progress?.Report(new BackupProgress(
                                relativePath, index, files.Count, errors.Count,
                                copiedBytes + currentBytes, "복사 중", totalBytes, currentBytes));
                        });
                        copiedBytes += bytes;
                        copiedFiles++;
                        copied = true;
                        logger.Write("INFO", $"파일 복사 완료: {relativePath} ({bytes:N0}바이트)");
                        break;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception exception) when (attempt < RetryCount)
                    {
                        progress?.Report(new BackupProgress(
                            relativePath,
                            index,
                            files.Count,
                            errors.Count,
                            copiedBytes,
                            $"복사 재시도 {attempt}/{RetryCount - 1}: {exception.Message}",
                            totalBytes,
                            0,
                            $"복사 재시도 {attempt}/{RetryCount - 1}: {relativePath} — {exception.Message}"));
                        Task.Delay(TimeSpan.FromSeconds(2), token).GetAwaiter().GetResult();
                    }
                    catch (Exception exception)
                    {
                        errors.Add($"{relativePath}: {exception.Message}");
                        logger.Write("ERROR", $"파일 복사 실패: {relativePath} — {exception.Message}");
                    }
                }

                progress?.Report(new BackupProgress(
                    relativePath,
                    index + 1,
                    files.Count,
                    errors.Count,
                    copiedBytes,
                    copied ? "복사 완료" : "복사 실패",
                    totalBytes,
                    0,
                    copied ? $"완료: {relativePath}" : $"실패: {relativePath}"));
            }

            var status = errors.Count == 0
                ? BackupRunStatus.Completed
                : BackupRunStatus.CompletedWithErrors;
            logger.Write(status == BackupRunStatus.Completed ? "INFO" : "WARN",
                $"백업 종료: {status}, 성공 {copiedFiles:N0}개, 실패 {errors.Count:N0}개, {copiedBytes:N0}바이트");
            return new BackupRun(
                Guid.NewGuid(), job.Id, startedAt, DateTime.Now, snapshotPath,
                status, copiedFiles, errors.Count, copiedBytes, errors.ToArray(), logger.FilePath);
        }
        catch (OperationCanceledException)
        {
            logger.Write("WARN", $"백업 중지: 성공 {copiedFiles:N0}개, 실패 {errors.Count:N0}개");
            return new BackupRun(
                Guid.NewGuid(), job.Id, startedAt, DateTime.Now, snapshotPath,
                BackupRunStatus.Stopped, copiedFiles, errors.Count, copiedBytes, errors.ToArray(), logger.FilePath);
        }
        catch (Exception exception)
        {
            errors.Add(exception.Message);
            logger.Write("ERROR", $"백업 중단 오류: {exception}");
            return new BackupRun(
                Guid.NewGuid(), job.Id, startedAt, DateTime.Now, snapshotPath,
                BackupRunStatus.Failed, copiedFiles, errors.Count, copiedBytes, errors.ToArray(), logger.FilePath);
        }
    }

    private static (List<string> Directories, List<string> Files) EnumerateSource(
        string source,
        List<string> errors,
        CancellationToken cancellationToken)
    {
        var directories = new List<string>();
        var files = new List<string>();
        var pending = new Stack<string>();
        pending.Push(source);

        while (pending.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = pending.Pop();
            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(ToIoPath(current))
                    .Select(FromIoPath)
                    .ToArray();
            }
            catch (Exception exception)
            {
                if (current != source)
                    errors.Add($"{Path.GetRelativePath(source, current)}: {exception.Message}");
                else
                    throw;
                continue;
            }

            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                try
                {
                    var attributes = File.GetAttributes(ToIoPath(entry));
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        errors.Add($"{Path.GetRelativePath(source, entry)}: 링크 폴더/파일은 건너뛰었습니다.");
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        directories.Add(entry);
                        pending.Push(entry);
                    }
                    else
                    {
                        files.Add(entry);
                    }
                }
                catch (Exception exception)
                {
                    errors.Add($"{Path.GetRelativePath(source, entry)}: {exception.Message}");
                }
            }
        }

        directories.Sort(StringComparer.OrdinalIgnoreCase);
        files.Sort(StringComparer.OrdinalIgnoreCase);
        return (directories, files);
    }

    private static long CopyFile(
        string sourcePath,
        string targetPath,
        CancellationToken cancellationToken,
        Action<long>? progress = null)
    {
        var temporaryPath = targetPath + ".lbackup-partial";
        try
        {
            var sourceIoPath = ToIoPath(sourcePath);
            var targetIoPath = ToIoPath(targetPath);
            var temporaryIoPath = ToIoPath(temporaryPath);
            var sourceBefore = new FileInfo(sourceIoPath);
            var initialLength = sourceBefore.Length;
            var initialModified = sourceBefore.LastWriteTimeUtc;
            long copied = 0;

            using (var source = new FileStream(
                       sourceIoPath, FileMode.Open, FileAccess.Read,
                       FileShare.ReadWrite | FileShare.Delete, BufferSize, FileOptions.SequentialScan))
            using (var destination = new FileStream(
                       temporaryIoPath, FileMode.Create, FileAccess.Write, FileShare.None,
                       BufferSize, FileOptions.SequentialScan))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    destination.Write(buffer, 0, read);
                    copied += read;
                    progress?.Invoke(copied);
                }
                destination.Flush(flushToDisk: true);
            }

            var sourceAfter = new FileInfo(sourceIoPath);
            if (copied != initialLength || sourceAfter.Length != initialLength ||
                sourceAfter.LastWriteTimeUtc != initialModified)
                throw new IOException("복사하는 동안 원본 파일이 변경되었습니다.");

            File.SetLastWriteTimeUtc(temporaryIoPath, initialModified);
            File.Move(temporaryIoPath, targetIoPath, overwrite: true);
            return copied;
        }
        finally
        {
            if (File.Exists(ToIoPath(temporaryPath)))
                File.Delete(ToIoPath(temporaryPath));
        }
    }

    private static long GetTotalBytes(IEnumerable<string> files, List<string> errors)
    {
        long totalBytes = 0;
        foreach (var file in files)
        {
            try
            {
                totalBytes = checked(totalBytes + new FileInfo(ToIoPath(file)).Length);
            }
            catch (Exception exception)
            {
                errors.Add($"{file}: 파일 크기를 확인하지 못했습니다. {exception.Message}");
            }
        }
        return totalBytes;
    }

    private static string CreateUniqueSnapshotFolder(string dateFolder, DateTime startedAt)
    {
        var baseName = startedAt.ToString("HH-mm-ss");
        var candidate = Path.Combine(dateFolder, baseName);
        var suffix = 1;
        while (Directory.Exists(ToIoPath(candidate)) || File.Exists(ToIoPath(candidate)))
            candidate = Path.Combine(dateFolder, $"{baseName}_{suffix++:00}");
        return candidate;
    }

    private static string ToIoPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows() || fullPath.StartsWith(@"\\?\", StringComparison.Ordinal))
            return fullPath;
        return fullPath.StartsWith(@"\\", StringComparison.Ordinal)
            ? @"\\?\UNC\" + fullPath.TrimStart('\\')
            : @"\\?\" + fullPath;
    }

    private static string FromIoPath(string path)
    {
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            return @"\\" + path[8..];
        if (path.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            return path[4..];
        return path;
    }

    private static string SanitizeFolderName(string name)
    {
        var invalidCharacters = Path.GetInvalidFileNameChars();
        var safeName = new string(name.Select(character =>
            invalidCharacters.Contains(character) ? '_' : character).ToArray()).Trim();
        return string.IsNullOrWhiteSpace(safeName) ? "백업" : safeName;
    }
}

