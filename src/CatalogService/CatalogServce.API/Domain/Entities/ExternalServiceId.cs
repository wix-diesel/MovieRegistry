using System;
using System.ComponentModel.DataAnnotations;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 人物や映画に紐づく外部サービスのID（TMDB / IMDB / ...）
    /// </summary>
    public class ExternalServiceId
    {
        [Key]
        public long Id { get; set; }

        /// <summary>
        /// この外部IDが紐づく人物の Id（外部キー）
        /// </summary>
        public long? PersonId { get; set; }

        /// <summary>
        /// 人物へのナビゲーションプロパティ
        /// </summary>
        public Person? Person { get; set; }

        /// <summary>
        /// この外部IDが紐づく映画の Id（外部キー）
        /// </summary>
        public long? MovieId { get; set; }

        /// <summary>
        /// 映画へのナビゲーションプロパティ
        /// </summary>
        public Movie? Movie { get; set; }

        /// <summary>
        /// プロバイダー（列挙型で限定する）
        /// </summary>
        [Required]
        public ExternalProvider Provider { get; set; } = ExternalProvider.Unknown;

        /// <summary>
        /// プロバイダー側の ID（形式はプロバイダーによるので文字列にする）
        /// </summary>
        [Required]
        public string ExternalId { get; set; } = String.Empty;

        /// <summary>
        /// 外部サービスの参照 URL（任意）
        /// </summary>
        public string? Url { get; set; }

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
