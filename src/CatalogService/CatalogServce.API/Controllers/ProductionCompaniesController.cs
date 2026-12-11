using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// 映画制作会社に対する HTTP エンドポイントを提供するコントローラ。
    /// </summary>
    [Route("api/v1/production-companies")]
    [ApiController]
    public class ProductionCompaniesController : ControllerBase
    {
        private readonly IProductionCompanyService _service;

        public ProductionCompaniesController(IProductionCompanyService service)
        {
            _service = service;
        }

        /// <summary>
        /// 全制作会社を取得する GET エンドポイント。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public async Task<ActionResult<IEnumerable<ProductionCompanyDTO>>> Get()
        {
            var result = await _service.GetProductionCompanyDTOsAsync().ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 制作会社を追加する POST エンドポイント。
        /// </summary>
        [HttpPost]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<ProductionCompanyDTO>> Post([FromBody] string value)
        {
            var dto = new ProductionCompanyDTO { Name = value };
            var result = await _service.AddProductionCompanyAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return CreatedAtAction(nameof(Get), null, result.Value);
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 複数の制作会社を一括で追加する POST エンドポイント。
        /// 成功時は 201 Created を返します。失敗時は 400 Bad Request を返します。
        /// </summary>
        [HttpPost("bulk")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<IEnumerable<ProductionCompanyDTO>>> PostBulk([FromBody] List<string> values)
        {
            if (values is null || values.Count == 0)
            {
                return BadRequest("Request body must contain at least one company name.");
            }

            var dtos = values.Select(v => new ProductionCompanyDTO { Name = v }).ToList();
            var result = await _service.AddProductionCompaniesAsync(dtos).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return CreatedAtAction(nameof(Get), null, result.Value);
            }
            return BadRequest(result.Error?.Message);
        }

        /// <summary>
        /// 制作会社を更新する PUT エンドポイント。
        /// </summary>
        [HttpPut("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<ActionResult<ProductionCompanyDTO>> Put(int id, [FromBody] string value)
        {
            var dto = new ProductionCompanyDTO { Id = id, Name = value };
            var result = await _service.UpdateProductionCompanyAsync(dto).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return Ok(result.Value);
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }

        /// <summary>
        /// 制作会社を削除する DELETE エンドポイント。
        /// </summary>
        [HttpDelete("{id}")]
        [Authorize(Policy = FirebaseHumanDefaults.WriterCurrentPolicy)]
        public async Task<IActionResult> Delete(int id)
        {
            var result = await _service.DeleteProductionCompanyAsync(id).ConfigureAwait(false);
            if (result.IsSuccessful)
            {
                return NoContent();
            }
            else if (result.Error is KeyNotFoundException)
            {
                return NotFound($"Id {id} is not found.");
            }
            return BadRequest(result.Error);
        }
    }
}
