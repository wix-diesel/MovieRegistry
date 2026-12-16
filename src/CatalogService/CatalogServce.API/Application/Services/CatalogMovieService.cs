using DotNext;
using Microsoft.EntityFrameworkCore;
using MovieRegistry.Catalog.API.Application.Common;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieRegistry.Catalog.API.Application.Services;

/// <summary>既存の映画保存処理に、内部入力検証と原子的な外部 ID 重複拒否を付加する。</summary>
/// <param name="db">既存サービスと共有する DB。</param>
/// <param name="movies">既存の映画サービス。</param>
public sealed class CatalogMovieService(MovieDbContext db, MovieService movies)
{
    /// <summary>外部 ID を再送時の重複判定キーとして共有映画を登録・更新する。</summary>
    public Task<Result<MovieDetailDto>> SaveAsync(CatalogMovieWriteDto value, long? id = null) => SaveAsync(value, id, null);

    internal Task<Result<MovieDetailDto>> SaveAsync(CatalogMovieWriteDto value, long? id, Func<MovieDetailDto, Task>? recordCreation,
        bool fillMissing = false)
    {
        if (!Valid(value, id))
            return Task.FromResult(Result.FromException<MovieDetailDto>(new ArgumentException("映画入力が無効です。")));

        Task ValidateAsync() => ValidateRelationsAsync(value, id);
        var credits = new MovieCreditsInputDto { Cast = value.Credits.Cast.Cast<MovieCastCreditInputDto>().ToList(), Crew = value.Credits.Crew.Cast<MovieCrewCreditInputDto>().ToList() };
        var images = value.Images.Cast<RegisterImageDTO>().ToList();
        return id.HasValue
            ? movies.UpdateMovieAsync(new MovieUpdateDto
            {
                Id = id.Value, Title = value.Title, OriginalTitle = value.OriginalTitle,
                Countries = value.Countries, Languages = value.Languages, ReleasedDate = value.ReleasedDate,
                Runtime = value.Runtime, Overview = value.Overview, GenreIds = value.GenreIds.Select(item => (long)item).ToList(),
                SeriesIds = value.SeriesIds, TagIds = value.TagIds, ProductionCompanyIds = value.ProductionCompanyIds,
                Credits = credits, Images = images, ExternalIds = value.ExternalIds.Cast<ExternalServiceIdUpdateDTO>().ToList()
            }, ValidateAsync, fillMissing)
            : movies.AddMovieAsync(new MovieCreateDto
            {
                Title = value.Title, OriginalTitle = value.OriginalTitle, Countries = value.Countries, Languages = value.Languages,
                ReleasedDate = value.ReleasedDate ?? default, Runtime = value.Runtime, Overview = value.Overview,
                GenreIds = value.GenreIds, SeriesIds = value.SeriesIds, TagIds = value.TagIds,
                ProductionCompanyIds = value.ProductionCompanyIds, Credits = credits, Images = images,
                ExternalIds = value.ExternalIds.Select(item => new ExternalServiceIdRegisterDTO { Provider = item.Provider, ExternalId = item.ExternalId, Url = item.Url }).ToList()
            }, ValidateAsync, recordCreation);
    }

    private async Task ValidateRelationsAsync(CatalogMovieWriteDto value, long? id)
    {
        if (id.HasValue && !await db.Movies.AnyAsync(movie => movie.Id == id.Value))
            throw new KeyNotFoundException();

        foreach (var external in value.ExternalIds)
        {
            if (await db.ExternalIds.AnyAsync(item => item.MovieId != null && item.MovieId != id &&
                item.Provider == external.Provider && item.ExternalId == external.ExternalId))
                throw new ConflictException("外部 ID は登録済みです。");
        }

        if (await db.Tags.CountAsync(tag => value.TagIds.Contains(tag.Id) && tag.Kind == TagKind.Movie) != value.TagIds.Distinct().Count())
            throw new ArgumentException("映画用共有タグだけを指定してください。");
    }

    private static bool Valid(CatalogMovieWriteDto value, long? id) =>
        (id is null ? value.Id is null or 0 : id > 0 && (value.Id is null || value.Id == id)) &&
        !string.IsNullOrWhiteSpace(value.Title) && value.Runtime is not < 0 &&
        value.Countries is not null && value.Countries.All(Enum.IsDefined) &&
        value.Languages is not null && value.Languages.All(Enum.IsDefined) &&
        value.GenreIds is not null && value.GenreIds.All(item => item > 0) &&
        value.SeriesIds is not null && value.SeriesIds.All(item => item > 0) &&
        value.TagIds is not null && value.TagIds.All(item => item > 0) &&
        value.ProductionCompanyIds is not null && value.ProductionCompanyIds.All(item => item > 0) &&
        value.Images is not null && value.Images.All(item => item is not null && !string.IsNullOrWhiteSpace(item.Path)) &&
        value.ExternalIds is not null && (id.HasValue || value.ExternalIds.Count > 0) &&
        value.ExternalIds.All(item => item is not null && Enum.IsDefined(item.Provider) && item.Provider != ExternalProvider.Unknown && !string.IsNullOrWhiteSpace(item.ExternalId)) &&
        value.ExternalIds.Select(item => item.Provider).Distinct().Count() == value.ExternalIds.Count &&
        value.Credits?.Cast is not null && value.Credits.Crew is not null &&
        value.Credits.Cast.All(item => item is not null && item.PersonId > 0) &&
        value.Credits.Crew.All(item => item is not null && item.PersonId > 0 && Enum.IsDefined(item.Job) && item.Job != CreditRole.Cast);
}
