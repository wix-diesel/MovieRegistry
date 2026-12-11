using System;
using System.Collections.Generic;
using System.Text;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    public class Genre : INamedEntity
    {
        public int Id { get; set; }

        /// <summary>
        /// 
        /// </summary>
        public string Name { get; set; } = "";

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }
}
