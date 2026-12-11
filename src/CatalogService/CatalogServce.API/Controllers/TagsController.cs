using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.FileProviders;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieCollector.Shared.Enums;
using System.Threading.Tasks;

// For more information on enabling Web API for empty projects, visit https://go.microsoft.com/fwlink/?LinkID=397860

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// タグに対する HTTP エンドポイントを提供するコントローラ。
    /// サービスから返される <see cref="DotNext.Result{T}"/> を評価して適切な HTTP ステータスを返却します。
    /// </summary>
    [Route("api/v1/tags")]
    [ApiController]
    public class TagsController : ControllerBase
    {
        private readonly ILogger<TagsController> _logger;

        private readonly ITagService _tagService;

        public TagsController(ILogger<TagsController> logger, ITagService tagService)
        {
            _logger = logger;
            _tagService = tagService;
        }

        /// <summary>
        /// 指定された種別のタグを取得する GET エンドポイント。
        /// 成功時は 200 OK とタグ一覧、kind が不正な場合は 400、その他の失敗も 400 Bad Request を返します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<IEnumerable<TagDTO>>> GetTagsAsync([FromQuery] string? kind = null)
        {
            var kindError = TryResolveKind(kind, out var tagKind);
            if (kindError is not null) return kindError;

            var result = await _tagService.GetTagsAsync(tagKind).ConfigureAwait(false);
            return result.IsSuccessful ? Ok(result.Value) : ToErrorResult(result.Error);
        }

        /// <summary>
        /// 指定した ID のタグを 1 件取得する GET エンドポイント。
        /// 成功時は 200 OK とタグ、見つからない場合は 404 Not Found、その他の失敗は 400 Bad Request を返します。
        /// </summary>
        [HttpGet("{id:long}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<TagDTO>> GetTagAsync(long id)
        {
            var result = await _tagService.GetTagByIdAsync(id).ConfigureAwait(false);
            return result.IsSuccessful
                ? Ok(result.Value)
                : ToErrorResult(result.Error, $"Id {id} is not found.");
        }

        /// <summary>
        /// タグを指定された種別で追加する POST エンドポイント。
        /// 成功時は 201 Created を返します。
        /// </summary>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<TagDTO>> CreateTagAsync([FromBody] string value, [FromQuery] string? kind = null)
        {
            var kindError = TryResolveKind(kind, out var tagKind);
            if (kindError is not null) return kindError;

            var tag = new TagDTO() { Name = value };
            var result = await _tagService.AddTagAsync(tag, tagKind).ConfigureAwait(false);

            // 作成成功時は作成されたリソースを返す（Location は簡潔に null）
            return result.IsSuccessful ? Ok(result.Value) : ToErrorResult(result.Error);
        }

        /// <summary>
        /// 複数のタグを指定された種別で一括追加する POST エンドポイント。
        /// 成功時は 200 OK を返します。失敗時は 400 Bad Request を返します。
        /// </summary>
        [HttpPost("bulk")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<IEnumerable<TagDTO>>> CreateTagsAsync([FromBody] List<string> values, [FromQuery] string? kind = null)
        {
            var kindError = TryResolveKind(kind, out var tagKind);
            if (kindError is not null) return kindError;

            if (values is null || values.Count == 0)
            {
                return BadRequest("Request body must contain at least one tag name.");
            }

            var tagDTOs = values.Select(v => new TagDTO { Name = v }).ToList();
            var result = await _tagService.AddTagsAsync(tagDTOs, tagKind).ConfigureAwait(false);

            return result.IsSuccessful ? Ok(result.Value) : ToErrorResult(result.Error);
        }

        /// <summary>
        /// タグを更新する PUT エンドポイント。種別は変更できないため kind は受け取らない。
        /// 成功時は 200 OK、見つからない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        [HttpPut("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<TagDTO>> UpdateTagAsync(long id, [FromBody] string value)
        {
            var tag = new TagDTO() { Id = id, Name = value };
            var updatedTag = await _tagService.UpdateTagAsync(tag).ConfigureAwait(false);
            return updatedTag.IsSuccessful
                ? Ok(updatedTag.Value)
                : ToErrorResult(updatedTag.Error, $"Id {id} is not found.");
        }

        /// <summary>
        /// タグを削除する DELETE エンドポイント。
        /// 成功時は 204 No Content、見つからない場合は 404、その他は 400 を返します。
        /// </summary>
        [HttpDelete("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> DeleteTagAsync(long id)
        {
            var result = await _tagService.DeleteTagAsync(id).ConfigureAwait(false);
            return result.IsSuccessful
                ? NoContent()
                : ToErrorResult(result.Error, $"Id {id} is not found.");
        }

        /// <summary>
        /// kind クエリパラメータを解決します。不正な場合は 400 の ActionResult を返します（成功時は null）。
        /// </summary>
        private ActionResult? TryResolveKind(string? kind, out TagKind tagKind)
        {
            if (TryParseKind(kind, out tagKind))
            {
                return null;
            }
            return BadRequest($"kind '{kind}' is not supported.");
        }

        /// <summary>
        /// クエリ文字列の kind パラメータを TagKind に変換します。
        /// 省略時は movie として扱い、user を含む不正な値は null を返します（呼び出し元で 400 に変換）。
        /// </summary>
        private static bool TryParseKind(string? kind, out TagKind result)
        {
            if (string.IsNullOrEmpty(kind))
            {
                result = TagKind.Movie;
                return true;
            }

            if (string.Equals(kind, "movie", StringComparison.OrdinalIgnoreCase))
            {
                result = TagKind.Movie;
                return true;
            }

            if (string.Equals(kind, "person", StringComparison.OrdinalIgnoreCase))
            {
                result = TagKind.Person;
                return true;
            }

            // "user" を含むそれ以外の値は不正とする（本フィーチャーでは User 種別を受け付けない）
            result = default;
            return false;
        }

        /// <summary>
        /// Result の失敗を HTTP エラーレスポンスに変換します。
        /// <paramref name="notFoundMessage"/> が指定されていて例外が <see cref="KeyNotFoundException"/> の場合は 404、それ以外は 400 を返します。
        /// </summary>
        private ActionResult ToErrorResult(Exception? error, string? notFoundMessage = null)
        {
            if (notFoundMessage is not null && error is KeyNotFoundException)
            {
                return NotFound(notFoundMessage);
            }
            return BadRequest(error?.Message);
        }
    }
}
