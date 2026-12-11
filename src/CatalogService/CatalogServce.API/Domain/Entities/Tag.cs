using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using System.Text;
using MovieCollector.Shared.Enums;

namespace MovieRegistry.Catalog.API.Domain.Entities
{
    public class Tag : INamedEntity
    {
        public long Id { get; set; }

        public string Name { get; set; }

        /// <summary>
        /// タグの種別。登録後は変更不可
        /// </summary>
        public TagKind Kind { get; set; } = TagKind.Movie;

        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>
        /// このタグが割り当てられている映画（または人物）の件数。DB には保存せず、一覧取得時にリポジトリが集計して設定する
        /// </summary>
        [NotMapped]
        public int AssignmentCount { get; set; }
    }
}
