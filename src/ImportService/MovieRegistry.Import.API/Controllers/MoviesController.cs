using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API.Application.DTOs;
using MovieRegistry.Import.API.Application.Services;
using MovieRegister.MovieRegisterApi.Dto;
using MovieRegister.Services;

namespace MovieRegistry.Import.API.Controllers
{
    [Route("api/v1/[controller]")]
    [ApiController]
    [Authorize(FirebaseHumanDefaults.WriterCurrentPolicy)]
    public class MoviesController : ControllerBase
    {
        private readonly ILogger<MoviesController> _logger;
        private readonly IMovieImportApplicationService _importService;

        public MoviesController(
            ILogger<MoviesController> logger,
            IMovieImportApplicationService importService)
        {
            _logger = logger;
            _importService = importService;
        }

        /// <summary>同期登録の呼出しにインポート受付への移行を案内する。</summary>
        [HttpPost]
        [HttpPost("bulk")]
        public IActionResult Create() => Conflict("映画の登録にはインポート受付 API を使用してください。");

        /// <summary>
        /// CSV ファイルを受け取り、バックグラウンドで映画を登録します。
        /// バリデーション後にタスク ID を返し、処理はバックグラウンドで行われます。
        /// </summary>
        /// <param name="file">アップロードするCSVファイル</param>
        /// <param name="provider">外部プロバイダー</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <param name="contentType">全件に適用する作品種別。</param>
        /// <returns>タスク ID</returns>
        [HttpPost("import/csv/file")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> ImportCsvFile(IFormFile file, ExternalProvider provider, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip, [FromQuery] ExternalContentType? contentType = null)
        {
            if (contentType.HasValue && !Enum.IsDefined(contentType.Value))
            {
                return BadRequest("作品種別は映画またはドラマを指定してください。");
            }

            if (file == null || file.Length == 0)
            {
                return BadRequest("CSV ファイルが指定されていません。");
            }

            // ファイルの内容を読み込む
            using var reader = new StreamReader(file.OpenReadStream(), Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            var csvText = await reader.ReadToEndAsync(cancellationToken);

            // バリデーション
            if (!_importService.ValidateCsvText(csvText))
            {
                return BadRequest($"CSV に '{ImportCsvColumnName}' 列が見つかりません。");
            }

            // タスクを作成してキューに追加
            if (RegisterAuthorization.GetRequester(User) is not { } requester)
                return Forbid();

            var taskIdResult = await _importService.EnqueueCsvImportAsync(csvText, provider, requester, duplicateMode, cancellationToken, contentType);
            return ToEnqueueResponse(taskIdResult);
        }

        /// <summary>
        /// CSV テキストを受け取り、バックグラウンドで映画を登録します。
        /// バリデーション後にタスク ID を返し、処理はバックグラウンドで行われます。
        /// </summary>
        /// <param name="request">登録するCSVの内容と設定</param>
        /// <param name="provider">外部プロバイダー</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <param name="contentType">全件に適用する作品種別。</param>
        /// <returns>タスク ID</returns>
        [HttpPost("import/csv/text")]
        public async Task<IActionResult> ImportCsvText([FromBody] CsvImportRequest request, ExternalProvider provider, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip, [FromQuery] ExternalContentType? contentType = null)
        {
            if (contentType.HasValue && !Enum.IsDefined(contentType.Value))
            {
                return BadRequest("作品種別は映画またはドラマを指定してください。");
            }

            if (string.IsNullOrWhiteSpace(request.Csv))
            {
                return BadRequest("CSV テキストが指定されていません。");
            }

            // バリデーション
            if (!_importService.ValidateCsvText(request.Csv))
            {
                return BadRequest($"CSV に '{ImportCsvColumnName}' 列が見つかりません。");
            }

            // タスクを作成してキューに追加
            if (RegisterAuthorization.GetRequester(User) is not { } requester)
                return Forbid();

            var taskIdResult = await _importService.EnqueueCsvImportAsync(request.Csv, provider, requester, duplicateMode, cancellationToken, contentType);
            return ToEnqueueResponse(taskIdResult);
        }

        /// <summary>
        /// カンマまたは改行区切りの平文テキストを受け取り、バックグラウンドで映画を登録します。
        /// バリデーション後にタスク ID を返し、処理はバックグラウンドで行われます。
        /// </summary>
        /// <param name="request">カンマまたは改行で区切られた ID の一覧を含む平文テキスト</param>
        /// <param name="provider">外部プロバイダー</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <param name="contentType">全件に適用する作品種別。</param>
        /// <returns>タスク ID</returns>
        [HttpPost("import/text")]
        public async Task<IActionResult> ImportText([FromBody] PlainTextImportRequest request, ExternalProvider provider, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip, [FromQuery] ExternalContentType? contentType = null)
        {
            if (contentType.HasValue && !Enum.IsDefined(contentType.Value))
            {
                return BadRequest("作品種別は映画またはドラマを指定してください。");
            }

            if (string.IsNullOrWhiteSpace(request.Text))
            {
                return BadRequest("テキストが指定されていません。");
            }

            // タスクを作成してキューに追加
            if (RegisterAuthorization.GetRequester(User) is not { } requester)
                return Forbid();

            var taskIdResult = await _importService.EnqueuePlainTextImportAsync(request.Text, provider, requester, duplicateMode, cancellationToken, contentType);
            return ToEnqueueResponse(taskIdResult);
        }

        /// <summary>
        /// JSON の平文をもとに映画をバックグラウンドで一括登録します。
        /// バリデーション後にタスク ID を返し、処理はバックグラウンドで行われます。
        /// </summary>
        /// <param name="movies">登録する映画データの一覧。</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <returns>タスク ID</returns>
        [HttpPost("import/json")]
        public async Task<IActionResult> ImportJson([FromBody] IEnumerable<MovieImportDto> movies, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip)
        {
            if (duplicateMode == DuplicateHandlingMode.FillMissing)
                return BadRequest("不足項目の補完には TMDB ID を指定してください。");

            // バリデーション
            var movieList = movies?.ToList();
            if (!_importService.ValidateJsonMovies(movieList))
            {
                return BadRequest("映画データが指定されていないか、有効なデータがありません。");
            }

            // タスクを作成してキューに追加
            if (RegisterAuthorization.GetRequester(User) is not { } requester)
                return Forbid();

            var taskIdResult = await _importService.EnqueueJsonImportAsync(movieList!, requester, duplicateMode, cancellationToken);
            return ToEnqueueResponse(taskIdResult);
        }

        /// <summary>
        /// JSON ファイルをアップロードして映画をバックグラウンドで一括登録します。
        /// バリデーション後にタスク ID を返し、処理はバックグラウンドで行われます。
        /// </summary>
        /// <param name="file">アップロードする JSON ファイル</param>
        /// <param name="cancellationToken">キャンセル トークン。</param>
        /// <returns>タスク ID</returns>
        [HttpPost("import/json/file")]
        [Consumes("multipart/form-data")]
        public async Task<IActionResult> ImportJsonFile(IFormFile file, CancellationToken cancellationToken, DuplicateHandlingMode duplicateMode = DuplicateHandlingMode.Skip)
        {
            if (duplicateMode == DuplicateHandlingMode.FillMissing)
                return BadRequest("不足項目の補完には TMDB ID を指定してください。");

            if (file == null || file.Length == 0)
            {
                return BadRequest("JSON ファイルが指定されていません。");
            }

            await using var stream = file.OpenReadStream();

            List<MovieImportDto>? movies;
            try
            {
                var jsonOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
                jsonOptions.Converters.Add(new JsonStringEnumConverter());
                movies = await JsonSerializer.DeserializeAsync<List<MovieImportDto>>(stream, jsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                return BadRequest("JSON の形式が不正です。");
            }

            // バリデーション
            if (!_importService.ValidateJsonMovies(movies))
            {
                return BadRequest("映画データが指定されていないか、有効なデータがありません。");
            }

            // タスクを作成してキューに追加
            if (RegisterAuthorization.GetRequester(User) is not { } requester)
                return Forbid();

            var taskIdResult = await _importService.EnqueueJsonImportAsync(movies!, requester, duplicateMode, cancellationToken);
            return ToEnqueueResponse(taskIdResult);
        }

        private IActionResult ToEnqueueResponse(DotNext.Result<Guid> result)
        {
            if (result.IsSuccessful)
                return Accepted(new { taskId = result.Value });

            if (result.Error is ImportPayloadTooLargeException)
                return StatusCode(StatusCodes.Status413PayloadTooLarge, "インポート入力の保存サイズは 32 MiB 以下にしてください。");

            _logger.LogError(result.Error, "インポートタスクの作成に失敗しました。");
            return StatusCode(StatusCodes.Status500InternalServerError, "インポートタスクの作成中にエラーが発生しました。");
        }

        // CSV インポート列名
        private const string ImportCsvColumnName = "TMDB ID";
    }
}
