using System.Net;

namespace MovieRegister.Tmdb;

/// <summary>指定した種別と ID に該当する作品が TMDB に存在しないことを示す。</summary>
/// <param name="innerException">TMDB の 404 応答を示す例外。</param>
public sealed class TmdbTitleNotFoundException(HttpRequestException innerException)
    : HttpRequestException("TMDB に該当する作品が見つかりません。", innerException, HttpStatusCode.NotFound);
