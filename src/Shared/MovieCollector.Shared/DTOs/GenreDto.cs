namespace MovieCollector.Shared.DTOs
{
    public class GenreDto
    {
        public int Id { get; set; }

        /// <summary>
        /// ジャンル名
        /// </summary>
        public string Name { get; set; } = string.Empty;
    }
}
