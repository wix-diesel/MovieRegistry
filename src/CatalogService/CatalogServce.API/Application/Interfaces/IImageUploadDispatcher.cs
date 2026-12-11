using MovieRegistry.Catalog.API.Domain.Entities;
namespace MovieRegistry.Catalog.API.Application.Interfaces;

/// <summary>画像変換ジョブの登録と状態確認を行います。</summary>
public interface IImageUploadDispatcher
{
    /// <summary>DB に登録済みの画像について、非公開原本を保存します。</summary>
    Task<string> StageAsync(Stream input, string contentType, string folder, long entityId, Image image, CancellationToken cancellationToken = default);
    /// <summary>変換結果を DB に反映し、現在の状態を取得します。</summary>
    Task<ImageDto?> GetAsync(long imageId, CancellationToken cancellationToken = default);
}
