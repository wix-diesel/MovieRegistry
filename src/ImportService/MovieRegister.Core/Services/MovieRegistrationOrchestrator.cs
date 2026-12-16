using DotNext;
using MovieCollector.Shared.Authorization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MovieCollector.Shared.DTOs;
using MovieRegister.Domain;
using MovieRegister.MovieRegisterApi;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Options;
using MovieRegister.Tmdb;
using MovieCastCreditDto = MovieRegister.MovieRegisterApi.Dto.MovieCastCreditDto;
using MovieCrewCreditDto = MovieRegister.MovieRegisterApi.Dto.MovieCrewCreditDto;

namespace MovieRegister.Services;

/// <summary>
/// 映画登録フローの実装。
/// </summary>
public sealed class MovieRegistrationOrchestrator : IMovieRegistrationOrchestrator
{
	private readonly IEnumerable<IExternalMovieDataProvider> _providers;
	private readonly IMovieRegisterApiClient _apiClient;
	private readonly IImageDownloader _imageDownloader;
	private readonly ImageRegistrationOptions _imageRegistrationOptions;
	private readonly ILogger<MovieRegistrationOrchestrator> _logger;

	/// <summary>
	/// <see cref="MovieRegistrationOrchestrator"/> の新しいインスタンスを生成する。
	/// </summary>
	public MovieRegistrationOrchestrator(
		IEnumerable<IExternalMovieDataProvider> providers,
		IMovieRegisterApiClient apiClient,
		IImageDownloader imageDownloader,
		IOptions<ImageRegistrationOptions> imageRegistrationOptions,
		ILogger<MovieRegistrationOrchestrator> logger)
	{
		_providers = providers;
		_apiClient = apiClient;
		_imageDownloader = imageDownloader;
		_imageRegistrationOptions = imageRegistrationOptions.Value;
		_logger = logger;
	}

	/// <summary>
	/// アップロード モードが有効かどうか。
	/// </summary>
	private bool IsUploadMode => _imageRegistrationOptions.Mode == ImageRegistrationMode.Upload;

	/// <inheritdoc />
	public Task<RegisterMovieResult> RegisterAsync(ExternalMovieId externalMovieId, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip)
		=> RegisterAsync(externalMovieId, cancellationToken, duplicateMode, forBroadcast: false);

	/// <inheritdoc />
	public async Task<Result<RegisterMovieResult>> RegisterBroadcastMovieAsync(ExternalMovieId externalMovieId, CancellationToken cancellationToken)
	{
		try
		{
			var registered = await RegisterAsync(externalMovieId, cancellationToken, DuplicateHandlingMode.Skip, forBroadcast: true);
			return Result.FromValue(registered);
		}
		catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
		{
			return Result.FromException<RegisterMovieResult>(ex);
		}
	}

	private async Task<RegisterMovieResult> RegisterAsync(ExternalMovieId externalMovieId, CancellationToken cancellationToken,
		DuplicateHandlingMode duplicateMode, bool forBroadcast)
	{
		var provider = _providers.FirstOrDefault(p => p.Provider == externalMovieId.Provider);
		if (provider is null)
		{
			throw new InvalidOperationException($"プロバイダー {externalMovieId.Provider} は未対応です。");
		}

		_logger.LogInformation("{Provider} の ID {ExternalId} に紐づく映画登録を開始します。", externalMovieId.Provider, externalMovieId.ExternalId);

		var tmdb = provider as TmdbMovieDataProvider;
		MovieMetadata movie;
		IReadOnlyCollection<PersonMetadata> persons = [];
		if (tmdb is null)
		{
			var aggregate = await provider.GetMovieAsync(externalMovieId.ExternalId, cancellationToken, externalMovieId.ContentType);
			movie = aggregate.Movie;
			persons = aggregate.Persons;
		}
		else
		{
			movie = await tmdb.GetMovieMetadataAsync(externalMovieId.ExternalId, cancellationToken, externalMovieId.ContentType);
		}

		// スキップモードは存在確認のみ、更新モードはマージ用に既存映画の詳細を取得する
		MovieDetailDto? existing = null;
		if (forBroadcast)
		{
			existing = await FindExistingMovieAsync(movie, externalMovieId, cancellationToken);
			if (existing is not null)
				return new RegisterMovieResult(existing.Title, IsSkipped: true, MovieId: existing.Id);
		}
		else if (duplicateMode == DuplicateHandlingMode.FillMissing)
		{
			existing = await _apiClient.GetMovieByExternalIdAsync(externalMovieId.Provider.ToString(),
				externalMovieId.ExternalId, cancellationToken);
			if (existing is null)
				return new RegisterMovieResult(movie.OriginalTitle, IsSkipped: true);
		}
		else if (duplicateMode == DuplicateHandlingMode.Update)
		{
			existing = await FindExistingMovieAsync(movie, externalMovieId, cancellationToken);
		}
		else if (await IsDuplicateAsync(movie, externalMovieId, cancellationToken))
		{
			_logger.LogWarning("映画 '{Title}' は既に登録されているためスキップします。", movie.OriginalTitle);
			return new RegisterMovieResult(movie.OriginalTitle, IsSkipped: true);
		}

		var personIdMap = new Dictionary<PersonKey, long>();
		if (tmdb is not null)
		{
			var personKeys = movie.Credits.Select(credit => credit.Person).Distinct().ToArray();
			var matchedIds = await _apiClient.GetPersonIdsByTmdbIdsAsync(personKeys.Select(key => key.ExternalId), cancellationToken);
			foreach (var key in personKeys)
			{
				if (matchedIds.TryGetValue(key.ExternalId, out var personId))
				{
					personIdMap.Add(key, personId);
				}
			}

			persons = await tmdb.GetPersonDetailsAsync(personKeys.Where(key => !personIdMap.ContainsKey(key)), cancellationToken);
		}
		var genreIds = await EnsureGenresAsync(movie.Genres, cancellationToken);
		var seriesIds = await EnsureSeriesAsync(movie.SeriesName, movie.SeriesPosterPath, cancellationToken);
		var productionCompanyIds = await EnsureProductionCompaniesAsync(movie.ProductionCompanies, cancellationToken);
		await RegisterPersonsAsync(persons, personIdMap, tmdb, cancellationToken);
		var credits = BuildMovieCredits(movie.Credits, personIdMap);

		// 設定に応じて、外部 URL をそのまま登録するか、登録後にファイルとしてアップロードするかを切り替える
		var rawImages = movie.Images.DistinctBy(i => i.Path).Select(i => new RegisterImageDto { Path = i.Path, Description = i.Description }).ToList();
		// アップロードモードでは画像 URL を更新リクエストに含めない（ファイルアップロードで別管理のため既存を保持）
		var updateImages = IsUploadMode ? new List<RegisterImageDto>() : rawImages;

		// 更新モードで既存映画が見つかった場合は、空でない値でマージ更新する
		// （クレジット・画像・外部 ID は新しいデータが空でなければ置換、空なら既存を保持）。
		if (existing is not null)
		{
			var updateDto = BuildMergedUpdateDto(existing, movie, genreIds, seriesIds, productionCompanyIds, credits, updateImages);
			var updatedMovie = duplicateMode == DuplicateHandlingMode.FillMissing
				? await _apiClient.FillMissingMovieAsync(existing.Id, updateDto, cancellationToken)
				: await _apiClient.UpdateMovieAsync(existing.Id, updateDto, cancellationToken);
			if (duplicateMode == DuplicateHandlingMode.FillMissing && IsUploadMode && updatedMovie.Images.Count == 0)
				await UploadMovieImagesAsync(updatedMovie.Id, rawImages, cancellationToken);
			_logger.LogInformation("映画 '{Title}' を更新しました。", movie.OriginalTitle);
			return new RegisterMovieResult(movie.OriginalTitle, IsSkipped: false, MovieId: updatedMovie.Id);
		}

		var movieCreateDto = new MovieCreateDto
		{
			OriginalTitle = movie.OriginalTitle,
			Title = string.IsNullOrWhiteSpace(movie.LocalizedTitle) ? movie.OriginalTitle : movie.LocalizedTitle,
			Overview = movie.Overview,
			ReleasedDate = movie.ReleasedDate,
			Runtime = movie.Runtime,
			Countries = GetCountryCodes(movie.Countries),
			Languages = GetLanguageCodes(movie.Languages),
			GenreIds = genreIds.ToList(),
			SeriesIds = seriesIds.ToList(),
			ProductionCompanyIds = productionCompanyIds.ToList(),
			Credits = credits,
			Images = IsUploadMode ? new List<RegisterImageDto>() : rawImages,
			ExternalIds = movie.ExternalIds.Select(MapExternalId).ToList()
		};

		var createdMovie = forBroadcast
			? await _apiClient.CreateBroadcastMovieAsync(movieCreateDto, cancellationToken)
			: await _apiClient.CreateMovieAsync(movieCreateDto, cancellationToken);
		if (IsUploadMode)
		{
			await UploadMovieImagesAsync(createdMovie.Id, rawImages, cancellationToken);
		}

		_logger.LogInformation("映画登録が完了しました。");
		return new RegisterMovieResult(movie.OriginalTitle, IsSkipped: false, MovieId: createdMovie.Id);
	}

	/// <inheritdoc />
	public async Task<RegisterMovieResult> RegisterFromDtoAsync(
		MovieImportDto dto, CancellationToken cancellationToken,
		DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip, MovieImportMasterResolver? masterResolver = null)
	{
		_logger.LogInformation("JSON インポートによる映画登録を開始します: '{Title}'", dto.OriginalTitle);

		// スキップモードは存在確認のみ、更新モードはマージ用に既存映画の詳細を取得する
		MovieDetailDto? existing = null;
		if (duplicateMode == DuplicateHandlingMode.Update)
		{
			existing = await FindExistingMovieAsync(dto, cancellationToken);
		}
		else if (await IsDuplicateByTitleAsync(dto, cancellationToken))
		{
			_logger.LogWarning("映画 '{Title}' は既に登録されているためスキップします。", dto.OriginalTitle);
			return new RegisterMovieResult(dto.OriginalTitle, IsSkipped: true);
		}

		var (genreIds, tagIds, seriesIds, productionCompanyIds) = await (masterResolver ?? new MovieImportMasterResolver())
			.ResolveAsync(_apiClient, dto, cancellationToken);
		var personIdMap = await EnsurePersonsByNameAsync(dto.Credits, cancellationToken);
		var credits = BuildMovieCreditsFromImport(dto.Credits, personIdMap);
		// アップロードモードでは画像 URL を更新リクエストに含めない（既存を保持）
		var updateImages = IsUploadMode ? new List<RegisterImageDto>() : dto.Images;

		// 更新モードで既存映画が見つかった場合は、空でない値でマージ更新する
		// （クレジット・画像・外部 ID は新しいデータが空でなければ置換、空なら既存を保持）。
		if (existing is not null)
		{
			var mergedUpdateDto = BuildMergedUpdateDtoFromImport(existing, dto, genreIds, tagIds, seriesIds, productionCompanyIds, credits, updateImages);
			var updatedMovie = await _apiClient.UpdateMovieAsync(existing.Id, mergedUpdateDto, cancellationToken);
			_logger.LogInformation("映画 '{Title}' を更新しました。", dto.OriginalTitle);
			return new RegisterMovieResult(dto.OriginalTitle, IsSkipped: false, MovieId: updatedMovie.Id);
		}

		var movieCreateDto = new MovieCreateDto
		{
			OriginalTitle = dto.OriginalTitle,
			Title = string.IsNullOrWhiteSpace(dto.Title) ? dto.OriginalTitle : dto.Title,
			Overview = dto.Overview,
			ReleasedDate = dto.ReleasedDate,
			Runtime = dto.Runtime,
			Countries = dto.Countries.Select(c => Enum.Parse<CountryCode>(c.ToUpperInvariant())).ToList(),
			Languages = dto.Languages.Select(l => Enum.Parse<LanguageCode>(l.ToLowerInvariant())).ToList(),
			GenreIds = genreIds,
			TagIds = tagIds,
			SeriesIds = seriesIds,
			ProductionCompanyIds = productionCompanyIds,
			Credits = credits,
			Images = IsUploadMode ? new List<RegisterImageDto>() : dto.Images,
			ExternalIds = dto.ExternalIds
		};

		var createdMovie = await _apiClient.CreateMovieAsync(movieCreateDto, cancellationToken);
		if (IsUploadMode)
		{
			await UploadMovieImagesAsync(createdMovie.Id, dto.Images, cancellationToken);
		}

		_logger.LogInformation("映画登録が完了しました。");
		return new RegisterMovieResult(dto.OriginalTitle, IsSkipped: false, MovieId: createdMovie.Id);
	}

	/// <inheritdoc />
	public async Task UpdateFromDtoAsync(
		MovieImportDto dto, CancellationToken cancellationToken, MovieImportMasterResolver? masterResolver = null)
	{
		_logger.LogInformation("JSON インポートによる映画アップデートを開始します: '{Title}'", dto.OriginalTitle);

		// 既存映画を検索する（外部 ID またはタイトル＋公開日）
		var existing = await FindExistingMovieAsync(dto, cancellationToken);
		if (existing is null)
		{
			_logger.LogWarning("映画 '{Title}' は登録されていないためスキップします。", dto.OriginalTitle);
			return;
		}

		// ID 解決
		var (genreIds, tagIds, seriesIds, productionCompanyIds) = await (masterResolver ?? new MovieImportMasterResolver())
			.ResolveAsync(_apiClient, dto, cancellationToken);
		var personIdMap = await EnsurePersonsByNameAsync(dto.Credits, cancellationToken);
		var credits = BuildMovieCreditsFromImport(dto.Credits, personIdMap);

		// 画像データは更新しないため、既存の画像をそのまま渡す
		var existingImages = existing.Images
			.Select(i => new RegisterImageDto { Path = i.Path, Description = i.Description })
			.ToList();

		var movieUpdateDto = new MovieUpdateRequestDto
		{
			OriginalTitle = dto.OriginalTitle,
			Title = string.IsNullOrWhiteSpace(dto.Title) ? dto.OriginalTitle : dto.Title,
			Overview = dto.Overview,
			ReleasedDate = dto.ReleasedDate ?? existing.ReleasedDate,
			Runtime = dto.Runtime ?? existing.Runtime,
			Countries = dto.Countries.Select(c => Enum.Parse<CountryCode>(c.ToUpperInvariant())).ToList(),
			Languages = dto.Languages.Select(l => Enum.Parse<LanguageCode>(l.ToLowerInvariant())).ToList(),
			GenreIds = genreIds,
			TagIds = tagIds,
			SeriesIds = seriesIds,
			ProductionCompanyIds = productionCompanyIds,
			Credits = credits,
			Images = existingImages,
			ExternalIds = dto.ExternalIds
		};

		await _apiClient.UpdateMovieAsync(existing.Id, movieUpdateDto, cancellationToken);
		_logger.LogInformation("映画アップデートが完了しました。");
	}

	/// <summary>
	/// DTO 内の外部 ID またはタイトル＋公開日をもとに既存映画を検索する。
	/// 見つからない場合は null を返す。
	/// </summary>
	private async Task<MovieDetailDto?> FindExistingMovieAsync(MovieImportDto dto, CancellationToken cancellationToken)
	{
		// 外部 ID（TMDB）による検索
		var tmdbExternalId = dto.ExternalIds.FirstOrDefault(e => e.Provider == ExternalProvider.Tmdb);
		if (tmdbExternalId is not null)
		{
			var byExternalId = await _apiClient.GetMovieByExternalIdAsync("tmdb", tmdbExternalId.ExternalId, cancellationToken);
			if (byExternalId is not null)
			{
				return byExternalId;
			}
		}

		// タイトルと公開日による検索
		if (dto.ReleasedDate.HasValue && !string.IsNullOrWhiteSpace(dto.OriginalTitle))
		{
			var titleQueries = new List<string> { dto.OriginalTitle };
			if (!string.IsNullOrWhiteSpace(dto.Title) &&
			    !string.Equals(dto.Title, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase))
			{
				titleQueries.Add(dto.Title);
			}

			var candidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[0], cancellationToken)).Results;
			for (var i = 1; i < titleQueries.Count; i++)
			{
				var moreCandidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[i], cancellationToken)).Results;
				candidates.AddRange(moreCandidates);
			}

			var match = candidates
				.Where(c => c.ReleasedDate == dto.ReleasedDate.Value)
				.FirstOrDefault(c =>
					(!string.IsNullOrWhiteSpace(dto.Title) &&
					 string.Equals(c.Title, dto.Title, StringComparison.OrdinalIgnoreCase)) ||
					string.Equals(c.Title, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase) ||
					string.Equals(c.OriginalTitle, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase));

			if (match is not null)
			{
				return await _apiClient.GetMovieByIdAsync(match.Id, cancellationToken);
			}
		}

		return null;
	}

	/// <summary>
	/// インポートデータの外部 ID またはタイトル＋公開日をもとに既存映画の有無を判定する（詳細は取得しない）。
	/// </summary>
	private async Task<bool> IsDuplicateByTitleAsync(MovieImportDto dto, CancellationToken cancellationToken)
	{
		// 外部 ID による重複チェック
		var tmdbExternalId = dto.ExternalIds.FirstOrDefault(e => e.Provider == ExternalProvider.Tmdb);
		if (tmdbExternalId is not null)
		{
			var existing = await _apiClient.GetMovieByExternalIdAsync("tmdb", tmdbExternalId.ExternalId, cancellationToken);
			if (existing is not null)
			{
				return true;
			}
		}

		// タイトルと公開日による重複チェック
		if (dto.ReleasedDate.HasValue && !string.IsNullOrWhiteSpace(dto.OriginalTitle))
		{
			var titleQueries = new List<string> { dto.OriginalTitle };
			if (!string.IsNullOrWhiteSpace(dto.Title) &&
			    !string.Equals(dto.Title, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase))
			{
				titleQueries.Add(dto.Title);
			}

			var candidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[0], cancellationToken)).Results;
			for (var i = 1; i < titleQueries.Count; i++)
			{
				var moreCandidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[i], cancellationToken)).Results;
				candidates.AddRange(moreCandidates);
			}

			var duplicate = candidates
				.Where(c => c.ReleasedDate == dto.ReleasedDate.Value)
				.Any(c =>
					(!string.IsNullOrWhiteSpace(dto.Title) &&
					 string.Equals(c.Title, dto.Title, StringComparison.OrdinalIgnoreCase)) ||
					string.Equals(c.Title, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase) ||
					string.Equals(c.OriginalTitle, dto.OriginalTitle, StringComparison.OrdinalIgnoreCase));
			if (duplicate)
			{
				return true;
			}
		}

		return false;
	}

	private async Task<Dictionary<string, long>> EnsurePersonsByNameAsync(MovieImportCreditsDto credits, CancellationToken cancellationToken)
	{
		var allPersons = credits.Cast.Select(c => c.Person)
			.Concat(credits.Crew.Select(c => c.Person))
			.Where(p => !string.IsNullOrWhiteSpace(p.Name))
			.DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
			.ToList();

		var result = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
		var toCreate = new List<(string Name, PersonRegisterDto Dto, List<RegisterImageDto> Images)>();

		foreach (var person in allPersons)
		{
			var existing = await _apiClient.SearchPersonAsync(person.Name, cancellationToken);
			if (existing is not null)
			{
				result[person.Name] = existing.Id;
			}
			else
			{
				toCreate.Add((person.Name, new PersonRegisterDto
				{
					Name = person.Name,
					EnglishName = person.EnglishName,
					Gender = person.Gender,
					Birthday = person.Birthday,
					DeathDate = person.DeathDate,
					Biography = person.Biography,
					ImageUrls = IsUploadMode ? new List<RegisterImageDto>() : person.ImageUrls,
					ExternalIds = person.ExternalIds
				}, person.ImageUrls));
			}
		}

		if (toCreate.Count > 0)
		{
			var created = await _apiClient.CreatePersonsAsync(toCreate.Select(x => x.Dto), cancellationToken);
			if (created.Count != toCreate.Count)
			{
				throw new InvalidOperationException($"人物の一括登録で期待される {toCreate.Count} 件に対し {created.Count} 件が返されました。");
			}

			for (var i = 0; i < toCreate.Count; i++)
			{
				result[toCreate[i].Name] = created[i].Id;
				if (IsUploadMode)
				{
					await UploadPersonImagesAsync(created[i].Id, toCreate[i].Images, cancellationToken);
				}
			}
		}

		return result;
	}

	private static MovieCreditsDto BuildMovieCreditsFromImport(MovieImportCreditsDto credits, IReadOnlyDictionary<string, long> personIdMap)
	{
		var result = new MovieCreditsDto();
		foreach (var castCredit in credits.Cast)
		{
			if (string.IsNullOrWhiteSpace(castCredit.Person.Name) || !personIdMap.TryGetValue(castCredit.Person.Name, out var personId))
			{
				continue;
			}

			result.Cast.Add(new MovieCastCreditDto
			{
				PersonId = personId,
				CharacterName = castCredit.CharacterName
			});
		}

		foreach (var crewCredit in credits.Crew)
		{
			if (string.IsNullOrWhiteSpace(crewCredit.Person.Name) || !personIdMap.TryGetValue(crewCredit.Person.Name, out var personId))
			{
				continue;
			}

			result.Crew.Add(new MovieCrewCreditDto
			{
				PersonId = personId,
				Job = crewCredit.Job
			});
		}

		return result;
	}

	/// <summary>
	/// 外部 ID（TMDB）またはタイトル＋公開日をもとに既存映画を検索する。
	/// 見つからない場合は null を返す。
	/// </summary>
	private async Task<MovieDetailDto?> FindExistingMovieAsync(MovieMetadata movie, ExternalMovieId externalMovieId, CancellationToken cancellationToken)
	{
		// TMDB ID による検索
		var tmdbId = externalMovieId.Provider == ExternalProvider.Tmdb
			? externalMovieId.ExternalId
			: movie.ExternalIds.FirstOrDefault(e => e.Provider == ExternalProvider.Tmdb)?.ExternalId;

		if (tmdbId is not null)
		{
			var byExternalId = await _apiClient.GetMovieByExternalIdAsync("tmdb", tmdbId, cancellationToken);
			if (byExternalId is not null)
			{
				return byExternalId;
			}
		}

		// ローカライズ済みタイトルと原題の両方で検索し、候補をマージして検出の網羅性を高める
		if (movie.ReleasedDate.HasValue)
		{
			// 検索に使用するタイトル候補を作成（原題は常に含め、ローカライズ済みタイトルがあれば追加）
			var titleQueries = new List<string>();
			if (!string.IsNullOrWhiteSpace(movie.OriginalTitle))
			{
				titleQueries.Add(movie.OriginalTitle);
			}
			if (!string.IsNullOrWhiteSpace(movie.LocalizedTitle) &&
			    !string.Equals(movie.LocalizedTitle, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase))
			{
				titleQueries.Add(movie.LocalizedTitle);
			}

			if (titleQueries.Count > 0)
			{
				// 1つ目のタイトルで検索し、残りがあれば順次 Concat して候補をマージする
				IEnumerable<MovieSummaryDto> candidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[0], cancellationToken)).Results;
				for (var i = 1; i < titleQueries.Count; i++)
				{
					var moreCandidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[i], cancellationToken)).Results;
					candidates = candidates.Concat(moreCandidates);
				}

				var match = candidates
					.Where(c => c.ReleasedDate == movie.ReleasedDate.Value)
					.FirstOrDefault(c =>
						string.Equals(c.Title, movie.LocalizedTitle, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(c.Title, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(c.OriginalTitle, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase));
				if (match is not null)
				{
					return await _apiClient.GetMovieByIdAsync(match.Id, cancellationToken);
				}
			}
		}

		return null;
	}

	/// <summary>
	/// 外部 ID（TMDB）またはタイトル＋公開日をもとに既存映画の有無を判定する（詳細は取得しない）。
	/// </summary>
	private async Task<bool> IsDuplicateAsync(MovieMetadata movie, ExternalMovieId externalMovieId, CancellationToken cancellationToken)
	{
		// TMDB ID による重複チェック
		var tmdbId = externalMovieId.Provider == ExternalProvider.Tmdb
			? externalMovieId.ExternalId
			: movie.ExternalIds.FirstOrDefault(e => e.Provider == ExternalProvider.Tmdb)?.ExternalId;

		if (tmdbId is not null)
		{
			var existing = await _apiClient.GetMovieByExternalIdAsync("tmdb", tmdbId, cancellationToken);
			if (existing is not null)
			{
				return true;
			}
		}

		// ローカライズ済みタイトルと原題の両方で検索し、候補をマージして重複検出の網羅性を高める
		if (movie.ReleasedDate.HasValue)
		{
			var titleQueries = new List<string>();
			if (!string.IsNullOrWhiteSpace(movie.OriginalTitle))
			{
				titleQueries.Add(movie.OriginalTitle);
			}
			if (!string.IsNullOrWhiteSpace(movie.LocalizedTitle) &&
			    !string.Equals(movie.LocalizedTitle, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase))
			{
				titleQueries.Add(movie.LocalizedTitle);
			}

			if (titleQueries.Count > 0)
			{
				IEnumerable<MovieSummaryDto> candidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[0], cancellationToken)).Results;
				for (var i = 1; i < titleQueries.Count; i++)
				{
					var moreCandidates = (await _apiClient.SearchMoviesByTitleAsync(titleQueries[i], cancellationToken)).Results;
					candidates = candidates.Concat(moreCandidates);
				}

				var duplicate = candidates
					.Where(c => c.ReleasedDate == movie.ReleasedDate.Value)
					.Any(c =>
						string.Equals(c.Title, movie.LocalizedTitle, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(c.Title, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase) ||
						string.Equals(c.OriginalTitle, movie.OriginalTitle, StringComparison.OrdinalIgnoreCase));
				if (duplicate)
				{
					return true;
				}
			}
		}

		return false;
	}

	/// <summary>
	/// 外部データ（<see cref="MovieMetadata"/>）と既存映画をマージした更新 DTO を生成する。
	/// 空でない新しい値のみ反映し、空なら既存値を保持する。
	/// クレジット・画像・外部 ID は新しいデータが空でなければ置換、空ならカタログ側で既存値を保持する。
	/// </summary>
	private static MovieUpdateRequestDto BuildMergedUpdateDto(
		MovieDetailDto existing,
		MovieMetadata incoming,
		IReadOnlyCollection<int> newGenreIds,
		IReadOnlyCollection<int> newSeriesIds,
		IReadOnlyCollection<int> newProductionCompanyIds,
		MovieCreditsDto newCredits,
		List<RegisterImageDto> newImages)
	{
		var newCountries = GetCountryCodes(incoming.Countries);
		var newLanguages = GetLanguageCodes(incoming.Languages);

		return new MovieUpdateRequestDto
		{
			OriginalTitle = CoalesceString(incoming.OriginalTitle, existing.OriginalTitle),
			Title = CoalesceString(incoming.LocalizedTitle, existing.Title),
			Overview = CoalesceString(incoming.Overview, existing.Overview),
			ReleasedDate = incoming.ReleasedDate ?? existing.ReleasedDate,
			Runtime = incoming.Runtime ?? existing.Runtime,
			Countries = newCountries.Count > 0 ? newCountries : existing.Countries,
			Languages = newLanguages.Count > 0 ? newLanguages : existing.Languages,
			GenreIds = newGenreIds.Count > 0 ? newGenreIds.ToList() : existing.Genres.Select(g => g.Id).ToList(),
			SeriesIds = newSeriesIds.Count > 0 ? newSeriesIds.ToList() : existing.Series.Select(s => s.Id).ToList(),
			TagIds = existing.Tags.Select(t => t.Id).ToList(),
			ProductionCompanyIds = newProductionCompanyIds.Count > 0 ? newProductionCompanyIds.ToList() : existing.ProductionCompanies.Select(p => p.Id).ToList(),
			Credits = newCredits,
			Images = newImages,
			ExternalIds = incoming.ExternalIds.Select(MapExternalId).ToList()
		};
	}

	/// <summary>
	/// インポートデータ（<see cref="MovieImportDto"/>）と既存映画をマージした更新 DTO を生成する。
	/// 空でない新しい値のみ反映し、空なら既存値を保持する。
	/// クレジット・画像・外部 ID は新しいデータが空でなければ置換、空ならカタログ側で既存値を保持する。
	/// </summary>
	private static MovieUpdateRequestDto BuildMergedUpdateDtoFromImport(
		MovieDetailDto existing,
		MovieImportDto dto,
		IReadOnlyCollection<int> newGenreIds,
		IReadOnlyCollection<long> newTagIds,
		IReadOnlyCollection<int> newSeriesIds,
		IReadOnlyCollection<int> newProductionCompanyIds,
		MovieCreditsDto newCredits,
		List<RegisterImageDto> newImages)
	{
		var newCountries = dto.Countries.Select(c => Enum.Parse<CountryCode>(c.ToUpperInvariant())).ToList();
		var newLanguages = dto.Languages.Select(l => Enum.Parse<LanguageCode>(l.ToLowerInvariant())).ToList();

		return new MovieUpdateRequestDto
		{
			OriginalTitle = CoalesceString(dto.OriginalTitle, existing.OriginalTitle),
			Title = CoalesceString(dto.Title, existing.Title),
			Overview = CoalesceString(dto.Overview, existing.Overview),
			ReleasedDate = dto.ReleasedDate ?? existing.ReleasedDate,
			Runtime = dto.Runtime ?? existing.Runtime,
			Countries = newCountries.Count > 0 ? newCountries : existing.Countries,
			Languages = newLanguages.Count > 0 ? newLanguages : existing.Languages,
			GenreIds = newGenreIds.Count > 0 ? newGenreIds.ToList() : existing.Genres.Select(g => g.Id).ToList(),
			TagIds = newTagIds.Count > 0 ? newTagIds.ToList() : existing.Tags.Select(t => t.Id).ToList(),
			SeriesIds = newSeriesIds.Count > 0 ? newSeriesIds.ToList() : existing.Series.Select(s => s.Id).ToList(),
			ProductionCompanyIds = newProductionCompanyIds.Count > 0 ? newProductionCompanyIds.ToList() : existing.ProductionCompanies.Select(p => p.Id).ToList(),
			Credits = newCredits,
			Images = newImages,
			ExternalIds = dto.ExternalIds
		};
	}

	/// <summary>
	/// 新しい値が空でなければそれを、空であれば既存値を返す。
	/// </summary>
	private static string CoalesceString(string? incoming, string existing)
		=> string.IsNullOrWhiteSpace(incoming) ? existing : incoming;

	private static List<CountryCode> GetCountryCodes(IEnumerable<CountryMetadata> countries)
	{
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var result = new List<CountryCode>();
		foreach (var country in countries)
		{
			if (!string.IsNullOrWhiteSpace(country.IsoCode) && seen.Add(country.IsoCode))
			{
				result.Add(Enum.Parse<CountryCode>(country.IsoCode.ToUpperInvariant()));
			}
		}
		return result;
	}

	private static List<LanguageCode> GetLanguageCodes(IEnumerable<LanguageMetadata> languages)
	{
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var result = new List<LanguageCode>();
		foreach (var language in languages)
		{
			if (!string.IsNullOrWhiteSpace(language.IsoCode) && seen.Add(language.IsoCode))
            {
                // "und" は不明な言語を表す ISO 639-2 コードで、API 側で特別扱いされている可能性があるため除外する
                // "xx" はTMDBではサイレント映画に使用されるコードであるため除外する
                if (language.IsoCode == "und" || language.IsoCode == "xx")
				{
					continue;
				}
				result.Add(Enum.Parse<LanguageCode>(language.IsoCode.ToLowerInvariant()));
			}
        }

        return result;
	}

	private async Task<IReadOnlyCollection<int>> EnsureGenresAsync(IEnumerable<GenreMetadata> genres, CancellationToken cancellationToken)
	{
		var existingGenres = await _apiClient.GetGenresAsync(cancellationToken);
		var genreLookup = existingGenres.ToDictionary(g => g.Name, StringComparer.OrdinalIgnoreCase);
		var result = new List<int>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var toCreate = new List<string>();

		foreach (var genre in genres)
		{
			if (string.IsNullOrWhiteSpace(genre.Name) || !seen.Add(genre.Name))
			{
				continue;
			}

			if (genreLookup.TryGetValue(genre.Name, out var dto))
			{
				result.Add(dto.Id);
			}
			else
			{
				toCreate.Add(genre.Name);
			}
		}

		if (toCreate.Count > 0)
		{
			var created = await _apiClient.CreateGenresAsync(toCreate, cancellationToken);
			foreach (var dto in created)
			{
				genreLookup[dto.Name] = dto;
				result.Add(dto.Id);
			}
		}

		return result;
	}

	private async Task<IReadOnlyCollection<int>> EnsureSeriesAsync(string? seriesName, string? posterPath, CancellationToken cancellationToken)
	{
		if (string.IsNullOrWhiteSpace(seriesName))
		{
			return Array.Empty<int>();
		}

		var existingSeries = await _apiClient.GetSeriesAsync(cancellationToken);
		var match = existingSeries.FirstOrDefault(s => string.Equals(s.Name, seriesName, StringComparison.OrdinalIgnoreCase));
		if (match is null)
		{
			match = await _apiClient.CreateSeriesAsync(new SeriesDto { Name = seriesName, PosterPath = posterPath }, cancellationToken);
		}

		return new[] { match.Id };
	}

	private async Task<IReadOnlyCollection<int>> EnsureProductionCompaniesAsync(IEnumerable<ProductionCompanyMetadata> productionCompanies, CancellationToken cancellationToken)
	{
		var existing = await _apiClient.GetProductionCompaniesAsync(cancellationToken);
		var lookup = existing.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
		var result = new List<int>();
		var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		var toCreate = new List<string>();

		foreach (var company in productionCompanies)
		{
			if (string.IsNullOrWhiteSpace(company.Name) || !seen.Add(company.Name))
			{
				continue;
			}

			if (lookup.TryGetValue(company.Name, out var dto))
			{
				result.Add(dto.Id);
			}
			else
			{
				toCreate.Add(company.Name);
			}
		}

		if (toCreate.Count > 0)
		{
			var created = await _apiClient.CreateProductionCompaniesAsync(toCreate, cancellationToken);
			foreach (var dto in created)
			{
				lookup[dto.Name] = dto;
				result.Add(dto.Id);
			}
		}

		return result;
	}

	private async Task RegisterPersonsAsync(
		IReadOnlyCollection<PersonMetadata> persons, Dictionary<PersonKey, long> personIds,
		TmdbMovieDataProvider? tmdb, CancellationToken cancellationToken)
	{
		var newPersons = new List<PersonMetadata>();
		foreach (var person in persons)
		{
			var personId = tmdb is null
				? (await _apiClient.SearchPersonAsync(person.Name, cancellationToken))?.Id
				: await _apiClient.FindPersonIdWithoutTmdbIdAsync(person.Name, cancellationToken);
			if (personId is not null)
			{
				personIds[person.Key] = personId.Value;
			}
			else
			{
				newPersons.Add(person);
			}
		}

		if (newPersons.Count == 0)
		{
			return;
		}

		IReadOnlyCollection<PersonMetadata> peopleToCreate = tmdb is null
			? newPersons
			: await tmdb.AddEnglishNamesAsync(newPersons, cancellationToken);
		var registrations = peopleToCreate.Select(person =>
		{
			var images = person.Images.DistinctBy(image => image.Path)
				.Select(image => new RegisterImageDto { Path = image.Path, Description = image.Description }).ToList();
			var dto = new PersonRegisterDto
			{
				Name = person.Name,
				Gender = person.Gender,
				EnglishName = person.EnglishName,
				Birthday = person.Birthday,
				DeathDate = person.DeathDate,
				Biography = person.Biography ?? string.Empty,
				ImageUrls = IsUploadMode ? [] : images,
				ExternalIds = person.ExternalIds.Select(MapExternalId).ToList()
			};
			return (person.Key, Dto: dto, Images: images);
		});

		foreach (var batch in registrations.Chunk(100))
		{
			var created = await _apiClient.CreatePersonsAsync(batch.Select(item => item.Dto), cancellationToken);
			if (created.Count != batch.Length)
			{
				throw new InvalidOperationException($"Bulk person creation returned {created.Count} results but expected {batch.Length}.");
			}

			// 一括作成の応答は入力順で返る。
			for (var i = 0; i < batch.Length; i++)
			{
				personIds[batch[i].Key] = created[i].Id;
				if (IsUploadMode)
				{
					await UploadPersonImagesAsync(created[i].Id, batch[i].Images, cancellationToken);
				}
			}
		}
	}

	private static MovieCreditsDto BuildMovieCredits(IEnumerable<MovieCreditMetadata> credits, IReadOnlyDictionary<PersonKey, long> personIdMap)
	{
		var result = new MovieCreditsDto();
		foreach (var credit in credits)
		{
			if (!personIdMap.TryGetValue(credit.Person, out var personId))
			{
				continue;
			}

			if (credit.Role == CreditRole.Cast)
			{
				// CharacterName can be null from TMDB, use null-coalescing operator for safety
				result.Cast.Add(new MovieCastCreditDto
				{
					PersonId = personId,
					CharacterName = credit.CharacterName ?? string.Empty
				});
			}
			else
			{
				// Crew credits don't have CharacterName, only Job
				result.Crew.Add(new MovieCrewCreditDto
				{
					PersonId = personId,
					Job = credit.Role
				});
			}
		}

		return result;
	}

	/// <summary>
	/// 画像 URL からファイルをダウンロードし、映画にアップロードする。
	/// 失敗した画像はスキップし、登録処理は継続する。
	/// </summary>
	private async Task UploadMovieImagesAsync(long movieId, IEnumerable<RegisterImageDto> images, CancellationToken cancellationToken)
	{
		foreach (var image in images)
		{
			try
			{
				var downloaded = await _imageDownloader.DownloadAsync(image.Path, cancellationToken);
				await _apiClient.UploadMovieImageAsync(movieId, downloaded.Content, downloaded.FileName, downloaded.ContentType, cancellationToken);
			}
			catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
			{
				_logger.LogWarning(ex, "映画 {MovieId} への画像アップロードに失敗したためスキップします: {Url}", movieId, image.Path);
			}
		}
	}

	/// <summary>
	/// 画像 URL からファイルをダウンロードし、人物にアップロードする。
	/// 失敗した画像はスキップし、登録処理は継続する。
	/// </summary>
	private async Task UploadPersonImagesAsync(long personId, IEnumerable<RegisterImageDto> images, CancellationToken cancellationToken)
	{
		foreach (var image in images)
		{
			try
			{
				var downloaded = await _imageDownloader.DownloadAsync(image.Path, cancellationToken);
				await _apiClient.UploadPersonImageAsync(personId, downloaded.Content, downloaded.FileName, downloaded.ContentType, cancellationToken);
			}
			catch (Exception ex) when (ex is not (OperationCanceledException or ImportAuthorizationException))
			{
				_logger.LogWarning(ex, "人物 {PersonId} への画像アップロードに失敗したためスキップします: {Url}", personId, image.Path);
			}
		}
	}

	private static ExternalServiceIdRegisterDto MapExternalId(ExternalIdMetadata externalId)
		=> new()
		{
			Provider = externalId.Provider,
			ExternalId = externalId.ExternalId,
			Url = externalId.Url
		};

}
