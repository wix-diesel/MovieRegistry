using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Domain;
using System.Collections.Generic;
using System.Linq;

namespace MovieRegistry.Catalog.API.Controllers
{
    /// <summary>
    /// 国（Countries）の静的一覧エンドポイント。
    /// 国は ISO 3166-1 Alpha-2 で静的に管理されます。
    /// </summary>
    [Route("api/v1/countries")]
    [ApiController]
    public class CountriesController : ControllerBase
    {
        private readonly CountryInfoProvider _countryInfoProvider;

        public CountriesController(CountryInfoProvider countryInfoProvider)
        {
            _countryInfoProvider = countryInfoProvider;
        }

        /// <summary>
        /// ISO 3166-1 Alpha-2 に基づく全ての国をページング付きで取得します。
        /// </summary>
        [HttpGet]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public ActionResult<IEnumerable<CountryDTO>> Get(int skip = 0, int take = 50)
        {
            if (skip < 0 || take < 0)
            {
                return BadRequest("skip and take must be 0 or greater.");
            }

            var countries = _countryInfoProvider.GetAll()
                .OrderBy(c => c.IsoCode)
                .Skip(skip).Take(take)
                .Select(c => new CountryDTO { IsoCode = c.IsoCode, Name = c.Name })
                .ToList();
            return Ok(countries);
        }

        /// <summary>
        /// 指定した ISO コードの国を取得します。
        /// 成功時は 200 OK、見つからない場合は 404 を返します。
        /// </summary>
        [HttpGet("iso/{isoCode}")]
        [Authorize(Policy = FirebaseHumanDefaults.ReaderPolicy)]
        public ActionResult<CountryDTO> GetByIso(string isoCode)
        {
            var country = _countryInfoProvider.GetByIso(isoCode);
            if (country is null)
            {
                return NotFound($"IsoCode {isoCode} is not found.");
            }
            return Ok(new CountryDTO { IsoCode = country.Value.IsoCode, Name = country.Value.Name });
        }
    }
}

