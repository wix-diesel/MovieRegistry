using System.Collections.Generic;

namespace MovieCollector.Shared.DTOs
{
    public class SeriesDto
    {
        public int Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public string? PosterPath { get; set; }

        /// <summary>
        /// 背景画像（横長）のパス
        /// </summary>
        public string? BackdropPath { get; set; }

        public string? Description { get; set; }

        /// <summary>
        /// 新規登録時に収録する映画 ID の一覧。配列の順番で登録します。
        /// </summary>
        public List<long>? MovieIds { get; set; }

        public int MovieCount { get; set; }

        public List<MovieSummaryDto> Movies { get; set; } = new();
    }
}
