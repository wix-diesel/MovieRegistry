using System;
using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Domain.Entities;

public class Person
{
    [Key]
    public long Id { get; set; }

    /// <summary>
    /// 英語名
    /// </summary>
    public string? EnglishName { get; set; }

    /// <summary>
    /// 性別
    /// </summary>
    public Gender Gender { get; set; }

    /// <summary>
    /// 名前（翻訳名）
    /// </summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>
    /// 誕生日
    /// </summary>
    public DateOnly? Birthday { get; set; }

    /// <summary>
    /// 死亡日
    /// </summary>
    public DateOnly? DeathDate { get; set; }

    /// <summary>
    /// 説明
    /// </summary>
    public string Biography { get; set; } = string.Empty;

    /// <summary>
    /// 写真
    /// </summary>
    public List<Image> Images { get; set; } = new List<Image>();

    /// <summary>
    /// 外部IDの一覧（TMDB / IMDB / そのほか）
    /// </summary>
    public List<ExternalServiceId> ExternalIds { get; set; } = new List<ExternalServiceId>();

    /// <summary>
    /// 付与されたタグの一覧
    /// </summary>
    public List<Tag> Tags { get; set; } = new List<Tag>();

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>
    /// 指定した別の Person インスタンスの基本プロパティでこのインスタンスを更新します。
    /// Images / ExternalIds の差分同期は行いません（リポジトリ側で処理してください）。
    /// </summary>
    /// <param name="source">更新元の Person</param>
    public void Update(Person source)
    {
        if (source is null) throw new ArgumentNullException(nameof(source));

        Name = source.Name;
        EnglishName = source.EnglishName;
        Gender = source.Gender;
        Birthday = source.Birthday;
        DeathDate = source.DeathDate;
        Biography = source.Biography;
        UpdatedAt = DateTime.UtcNow;
    }
}
