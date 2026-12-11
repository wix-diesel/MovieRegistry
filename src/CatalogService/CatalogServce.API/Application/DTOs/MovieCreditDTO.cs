using MovieRegistry.Catalog.API.Domain.Entities;

namespace MovieRegistry.Catalog.API.Application.DTOs
{
    /// <summary>
    /// 映画クレジット入力用DTO（レガシー - 互換性のために残す）
    /// </summary>
    [Obsolete("Use MovieCastCreditInputDto and MovieCrewCreditInputDto instead")]
    public class MovieCreditDTO
    {
        public long PersonId { get; set; }

        /// <summary>
        /// 
        /// </summary>
        public CreditRole Role { get; set; }

        /// <summary>
        /// 役名
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;
    }

    /// <summary>
    /// 俳優クレジット入力用DTO
    /// </summary>
    public class MovieCastCreditInputDto
    {
        public long PersonId { get; set; }

        /// <summary>
        /// 役名
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;
    }

    /// <summary>
    /// スタッフクレジット入力用DTO
    /// </summary>
    public class MovieCrewCreditInputDto
    {
        public long PersonId { get; set; }

        /// <summary>
        /// 担当職種
        /// </summary>
        public CreditRole Job { get; set; }
    }

    /// <summary>
    /// 映画クレジット入力用DTO（俳優・スタッフを分けた形式）
    /// </summary>
    public class MovieCreditsInputDto
    {
        /// <summary>
        /// 俳優クレジット一覧
        /// </summary>
        public List<MovieCastCreditInputDto> Cast { get; set; } = new();

        /// <summary>
        /// スタッフクレジット一覧
        /// </summary>
        public List<MovieCrewCreditInputDto> Crew { get; set; } = new();
    }
}
