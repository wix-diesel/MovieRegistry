using MovieCollector.Shared.Enums;

namespace MovieCollector.Shared.DTOs
{
    public class TagDto
    {
        public long Id { get; set; }

        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// タグの種別。既定は <see cref="TagKind.Movie"/>
        /// </summary>
        public TagKind Kind { get; set; } = TagKind.Movie;

        /// <summary>
        /// このタグが割り当てられている映画（または人物）の件数。一覧取得以外では 0
        /// </summary>
        public int AssignmentCount { get; set; }
    }
}
