using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Models;
using System.Threading.Tasks;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// ジャンルに対する HTTP エンドポイントを提供するコントローラ。
    /// サービスが返す <see cref="DotNext.Result{T}"/> を評価して適切な HTTP ステータスを返却します。
    /// </summary>
    [Route("api/v1/genres")]
    [ApiController]
    public class GenresController : ControllerBase
    {
        private readonly IGenreService _genreService;

        public GenresController(IGenreService genreService)
        {
            _genreService = genreService;
        }

        /// <summary>
        /// ジャンルを取得する GET エンドポイント。query が指定された場合は名前で絞り込みます。
        /// 成功時は 200 OK とジャンル一覧、失敗時は 400 Bad Request を返します。
        /// </summary>
        /// <param name="query">ジャンル名の検索クエリ（省略時は全件取得）。</param>
        [HttpGet("search")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<IEnumerable<GenreDTO>>> Search([FromQuery] string? query = null)
        {
            var result = await _genreService.SearchGenreDTOsAsync(query).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else
            {
                // 取得失敗（例: DB エラー等）は BadRequest として返す
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// ジャンルを追加する POST エンドポイント。
        /// 成功時は 201 Created を返します。失敗時は 400 Bad Request を返します。
        /// </summary>
        /// <param name="value">追加するジャンル名（リクエストボディ）</param>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<GenreDTO>> Post([FromBody] string value)
        {
            var newGenre = new GenreDTO { Name = value };
            var result = await _genreService.AddGenreAsync(newGenre).ConfigureAwait(false);

            if (result.IsSuccessful)
            {
                return CreatedAtAction(nameof(Search), null, result.Value);
            }
            else
            {
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// 複数のジャンルを一括で追加する POST エンドポイント。
        /// 成功時は 201 Created を返します。失敗時は 400 Bad Request を返します。
        /// </summary>
        /// <param name="values">追加するジャンル名のリスト（リクエストボディ）</param>
        [HttpPost("bulk")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<IEnumerable<GenreDTO>>> PostBulk([FromBody] List<string> values)
        {
            if (values is null || values.Count == 0)
            {
                return BadRequest("Request body must contain at least one genre name.");
            }

            var genreDTOs = values.Select(v => new GenreDTO { Name = v }).ToList();
            var result = await _genreService.AddGenresAsync(genreDTOs).ConfigureAwait(false);

            if (result.IsSuccessful)
            {
                return CreatedAtAction(nameof(Search), null, result.Value);
            }
            else
            {
                return BadRequest(result.Error?.Message);
            }
        }

        /// <summary>
        /// ジャンルを更新する PUT エンドポイント。
        /// 成功時は 200 OK、見つからない場合は 404 Not Found、その他は 400 Bad Request を返します。
        /// </summary>
        /// <param name="id">更新対象のジャンル ID</param>
        /// <param name="value">更新後のジャンル名（リクエストボディ）</param>
        [HttpPut("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<GenreDTO>> Put(int id, [FromBody] string value)
        {
            var updatedGenre = new GenreDTO { Id = id, Name = value };
            var result = await _genreService.UpdateGenreAsync(updatedGenre).ConfigureAwait(false);

            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                // サービスが KeyNotFoundException を返した場合は 404 を返す
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                return BadRequest(result.Error);
            }
        }

        /// <summary>
        /// ジャンルを削除する DELETE エンドポイント。
        /// 成功時は 204 No Content、見つからない場合は 404、その他は 400 を返します。
        /// </summary>
        /// <param name="id">削除対象のジャンル ID</param>
        [HttpDelete("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _genreService.DeleteGenreAsync(id).ConfigureAwait(false);

            if (result.IsSuccessful)
            {
                return NoContent();
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            else
            {
                return BadRequest(result.Error);
            }
        }
    }
}
