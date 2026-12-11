using MovieCollector.Shared.Enums;
using System.ComponentModel.DataAnnotations;

namespace MovieCollector.Shared.DTOs
{
    public class ExternalServiceIdDto
    {
        [Key]
        public long Id { get; set; }

        /// <summary>
        /// プロバイダー（列挙型で限定する）
        /// </summary>
        [Required]
        public ExternalProvider Provider { get; set; } = ExternalProvider.Unknown;

        /// <summary>
        /// プロバイダー側の ID（形式はプロバイダーによるので文字列にする）
        /// </summary>
        [Required]
        public string ExternalId { get; set; } = string.Empty;

        /// <summary>
        /// 外部サービスの参照 URL（任意）
        /// </summary>
        public string? Url { get; set; }
    }
}
