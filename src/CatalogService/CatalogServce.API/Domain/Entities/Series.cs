using System;
using System.Collections.Generic;
using System.Text;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    public class Series
    {
        public int Id { get; set; }
        public string Name { get; set; } = ""; // 例: "スター・ウォーズ", "マーベル・シネマティック・ユニバース"
        public string? PosterPath { get; set; }

        /// <summary>
        /// 背景画像（横長）のパス
        /// </summary>
        public string? BackdropPath { get; set; }

        /// <summary>
        /// シリーズの説明文
        /// </summary>
        public string? Description { get; set; }
    }
}
