using Microsoft.Extensions.Options;

namespace MovieRegistry.Import.API.Application.Services;

/// <summary>
/// ペイロードをローカルファイルシステムに保存する <see cref="IPayloadFileStorage"/> の実装。
/// DB にはファイル名（相対）のみを保存し、フルパスはこのクラスが <see cref="PayloadStorageOptions.BasePath"/> をもとに解決する。
/// </summary>
public sealed class LocalPayloadFileStorage : IPayloadFileStorage
{
    private readonly string? _basePath;

    /// <summary>
    /// <see cref="LocalPayloadFileStorage"/> の新しいインスタンスを生成する。
    /// </summary>
    public LocalPayloadFileStorage(IOptions<PayloadStorageOptions> options)
    {
        var basePath = options.Value.BasePath;
        _basePath = string.IsNullOrWhiteSpace(basePath) ? null : Path.GetFullPath(basePath);
    }

    /// <inheritdoc />
    public async Task<string> SaveAsync(Guid taskId, string payloadJson, CancellationToken cancellationToken)
    {
        var fileName = $"{taskId}.json";
        var fullPath = ResolveAndValidatePath(fileName);

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
            await File.WriteAllTextAsync(fullPath, payloadJson, cancellationToken);
            // DB に記録する値はファイル名（相対）のみ
            return fileName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException(
                $"タスク {taskId} のペイロードファイルの保存に失敗しました。保存先パス: {fullPath}",
                ex);
        }
    }

    /// <inheritdoc />
    public async Task<string> LoadAsync(string fileName, CancellationToken cancellationToken)
    {
        var fullPath = ResolveAndValidatePath(fileName);

        try
        {
            return await File.ReadAllTextAsync(fullPath, cancellationToken);
        }
        catch (FileNotFoundException ex)
        {
            throw new InvalidOperationException(
                $"ペイロードファイルが見つかりません。ファイルパス: {fullPath}",
                ex);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException(
                $"ペイロードファイルの読み込みに失敗しました。ファイルパス: {fullPath}",
                ex);
        }
    }

    /// <inheritdoc />
    public Task DeleteAsync(string fileName, CancellationToken cancellationToken)
    {
        var fullPath = ResolveAndValidatePath(fileName);

        try
        {
            if (File.Exists(fullPath))
            {
                File.Delete(fullPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new InvalidOperationException(
                $"ペイロードファイルの削除に失敗しました。ファイルパス: {fullPath}",
                ex);
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// ファイル名から絶対パスを解決し、<see cref="_basePath"/> 配下であることを検証する。
    /// パストラバーサル攻撃（"../etc/passwd" 等）を防ぐ。
    /// </summary>
    private string ResolveAndValidatePath(string fileName)
    {
        var basePath = _basePath ?? throw new InvalidOperationException("PayloadStorage:BasePath が設定されていません。");

        // Path.Combine + GetFullPath でトラバーサルを含む相対パスも解決される
        var fullPath = Path.GetFullPath(Path.Combine(basePath, fileName));

        // Path.GetRelativePath を使って basePath からの相対パスを取得し、
        // ".." で始まる場合は basePath 外を参照していると判断する。
        // これにより、区切り文字（\ と /）の混在や末尾スラッシュの有無を問わず正しく検証できる。
        var relativePath = Path.GetRelativePath(basePath, fullPath);
        if (relativePath.StartsWith("..", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"指定されたファイル名 '{fileName}' は許可されたディレクトリの外を参照しています。");
        }

        return fullPath;
    }
}
