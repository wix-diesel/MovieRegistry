using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using Riok.Mapperly.Abstractions;

namespace MovieRegistry.Catalog.API.Application.Mappers
{

    [Mapper]
    public partial class MovieMapper
    {
        // Entity → DTO (Summary)
        // Owned / ReviewScore はユーザーコンテキスト依存のためサービス層で設定する
        [MapperIgnoreTarget(nameof(MovieSummaryDto.Owned))]
        [MapperIgnoreTarget(nameof(MovieSummaryDto.ReviewScore))]
        [MapperIgnoreTarget(nameof(MovieSummaryDto.TmdbReviewScore))]
        public partial MovieSummaryDto ToSummaryDto(Movie movie);

        // Entity → DTO (Detail)
        // 外部サービスのレビュースコアはサービス層のヘルパーで設定する
        [MapperIgnoreTarget(nameof(MovieDetailDto.TmdbReviewScore))]
        [MapperIgnoreTarget(nameof(MovieDetailDto.TmdbVoteCount))]
        [MapperIgnoreTarget(nameof(MovieDetailDto.ImdbReviewScore))]
        [MapperIgnoreTarget(nameof(MovieDetailDto.ImdbVoteCount))]
        // 配信情報はグループ化・整列が必要なため、サービス層のヘルパーで設定する
        [MapperIgnoreTarget(nameof(MovieDetailDto.WatchProviders))]
        [MapperIgnoreTarget(nameof(MovieDetailDto.WatchPageUrl))]
        [MapProperty(nameof(Movie.ExternalIds), nameof(MovieDetailDto.ExternalIds))]
        [MapProperty(nameof(Movie.Credits), nameof(MovieDetailDto.Credits), Use = nameof(MapCredits))]
        [MapProperty(nameof(Movie.ProductionCompanies), nameof(MovieDetailDto.ProductionCompanies))]
        public partial MovieDetailDto ToDetailDto(Movie movie);

        // DTO → Entity（MovieCreateDto → Movie）
        [MapProperty(nameof(MovieCreateDto.ExternalIds), nameof(Movie.ExternalIds))]
        [MapProperty(nameof(MovieCreateDto.Credits), nameof(Movie.Credits), Use = nameof(MapCreditsInput))]
        [MapperIgnoreTarget(nameof(Movie.ProductionCompanies))]
        public partial Movie ToEntity(MovieCreateDto dto);

        // DTO → Entity（MovieUpdateDto → Movie）既存
        [MapProperty(nameof(MovieUpdateDto.ExternalIds), nameof(Movie.ExternalIds))]
        [MapProperty(nameof(MovieUpdateDto.Credits), nameof(Movie.Credits), Use = nameof(MapCreditsInput))]
        [MapperIgnoreTarget(nameof(Movie.ProductionCompanies))]
        public partial Movie ToEntity(MovieUpdateDto dto);

        // 既存エンティティ更新用（Id は無視する）
        [MapProperty(nameof(MovieUpdateDto.ExternalIds), nameof(Movie.ExternalIds))]
        [MapProperty(nameof(MovieUpdateDto.Credits), nameof(Movie.Credits), Use = nameof(MapCreditsInput))]
        [MapperIgnoreTarget(nameof(Movie.ProductionCompanies))]
        public partial void UpdateEntity(MovieUpdateDto dto, Movie entity);

        // カスタムマッピング: Entity → DTO (出力用)
        private static MovieCreditsDetailDto MapCredits(ICollection<MovieCredit>? credits)
        {
            var result = new MovieCreditsDetailDto();
            if (credits is null)
            {
                return result;
            }

            foreach (var credit in credits)
            {
                if (credit.Role == CreditRole.Cast)
                {
                    result.Cast.Add(new MovieCastCreditDto
                    {
                        PersonId = credit.PersonId,
                        CharacterName = credit.CharacterName,
                        PersonName = credit.Person?.Name ?? string.Empty,
                        PersonImageUrl = credit.Person?.Images?.FirstOrDefault()?.Path
                    });
                }
                else
                {
                    result.Crew.Add(new MovieCrewCreditDto
                    {
                        PersonId = credit.PersonId,
                        Job = credit.Role.ToString(),
                        PersonName = credit.Person?.Name ?? string.Empty,
                        PersonImageUrl = credit.Person?.Images?.FirstOrDefault()?.Path
                    });
                }
            }

            return result;
        }

        // カスタムマッピング: DTO → Entity (入力用)
        private static List<MovieCredit> MapCreditsInput(MovieCreditsInputDto creditsDto)
        {
            if (creditsDto is null)
            {
                return new List<MovieCredit>();
            }
            var result = new List<MovieCredit>();

            // Cast を追加
            foreach (var cast in creditsDto.Cast)
            {
                result.Add(new MovieCredit
                {
                    PersonId = cast.PersonId,
                    Role = CreditRole.Cast,
                    CharacterName = cast.CharacterName
                });
            }

            // Crew を追加
            foreach (var crew in creditsDto.Crew)
            {
                // Cast は Crew に含めない
                if (crew.Job == CreditRole.Cast)
                {
                    throw new ArgumentException("Cast role is not allowed in crew credits. Use the cast array instead.", nameof(creditsDto));
                }

                result.Add(new MovieCredit
                {
                    PersonId = crew.PersonId,
                    Role = crew.Job,
                    CharacterName = string.Empty
                });
            }

            return result;
        }

    }
}
