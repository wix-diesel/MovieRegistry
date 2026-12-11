using Microsoft.AspNetCore.Mvc;
using System.Text.Json.Serialization;

namespace MovieRegistry.Import.API;

/// <summary>
/// MovieRegistry.Import.API の JSON シリアライズ設定を構成する拡張メソッド。
/// </summary>
public static class JsonOptionsExtensions
{
    /// <summary>
    /// API レスポンスの enum を数値ではなく文字列としてシリアライズする。
    /// </summary>
    public static void ConfigureMovieRegisterJsonOptions(this JsonOptions options)
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    }
}
