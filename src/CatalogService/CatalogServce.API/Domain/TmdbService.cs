namespace MovieRegistry.Catalog.API.Models
{
    public class TmdbService
    {
        private readonly HttpClient _httpClient;
        private readonly string _apiKey;

        public TmdbService(HttpClient httpClient, IConfiguration config)
        {
            _httpClient = httpClient;
            _apiKey = config["Tmdb:ApiKey"] ?? throw new InvalidOperationException("TMDB API Key not configured.");
            _httpClient.BaseAddress = new Uri(config["Tmdb:BaseUrl"]!);
        }

        public async Task<TmdbMovieDto?> GetMovieAsync(int tmdbId)
        {
            var response = await _httpClient.GetAsync($"/movie/{tmdbId}?api_key={_apiKey}&language=ja-JP");

            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<TmdbMovieDto>();
        }

        public async Task<TmdbCreditsDto?> GetCreditsAsync(int tmdbId)
        {
            var response = await _httpClient.GetAsync($"/movie/{tmdbId}/credits?api_key={_apiKey}&language=ja-JP");
            if (!response.IsSuccessStatusCode)
                return null;

            return await response.Content.ReadFromJsonAsync<TmdbCreditsDto>();
        }

    }

    // TMDBから返ってくるJSONをマッピングするDTO
    public class TmdbMovieDto
    {
        public int Id { get; set; }
        public string Original_Title { get; set; } = string.Empty;
        public string Title { get; set; } = "";
        public string? Overview { get; set; }
        public string? Poster_Path { get; set; }
        public List<TmdbCountryDto> Production_Countries { get; set; } = new();
        public List<TmdbGenreDto> Genres { get; set; } = new();
    }

    public class TmdbCountryDto
    {
        public string Iso_3166_1 { get; set; } = "";
        public string Name { get; set; } = "";
    }

    public class TmdbGenreDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
    }

    public class TmdbCreditsDto
    {
        public List<TmdbCastDto> Cast { get; set; } = new();
        public List<TmdbCrewDto> Crew { get; set; } = new();
    }

    public class TmdbCastDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string? Character { get; set; }
        public string? Profile_Path { get; set; }
    }

    public class TmdbCrewDto
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Job { get; set; } = "";
        public string? Profile_Path { get; set; }
    }

}
