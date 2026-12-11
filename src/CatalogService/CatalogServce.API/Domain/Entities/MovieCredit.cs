using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    /// <summary>
    /// 映画と人の関係（監督・脚本・俳優など）
    /// </summary>
    public class MovieCredit
    {
        public long MovieId { get; set; }
        public Movie Movie { get; set; } = null!;

        public long PersonId { get; set; }
        public Person Person { get; set; } = null!;

        public CreditRole Role { get; set; }

        /// <summary>
        /// 役名
        /// </summary>
        public string CharacterName { get; set; } = string.Empty;
    }

}
