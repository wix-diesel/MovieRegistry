using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using MovieCollector.Shared.DTOs;
using MovieCollector.Shared.Enums;
using MovieRegistry.Import.API;
using System.Text.Json;

namespace MovieRegister.Tests;

/// <summary>
/// MovieRegistry.Import.API の JSON シリアライズ設定のテスト。
/// </summary>
public class JsonOptionsExtensionsTests
{
    [Fact]
    public void ConfigureMovieRegisterJsonOptions_SerializesEnumsAsStrings()
    {
        // Arrange
        var options = new JsonOptions();
        options.ConfigureMovieRegisterJsonOptions();
        var response = new ImportTaskStatusResponseDto
        {
            TaskId = Guid.Parse("11111111-1111-1111-1111-111111111111"),
            Status = ImportTaskStatus.InProgress,
            CreatedAt = DateTime.UnixEpoch,
            UpdatedAt = DateTime.UnixEpoch,
        };

        // Act
        var json = JsonSerializer.Serialize(response, options.JsonSerializerOptions);

        // Assert
        json.Should().Contain("\"status\":\"InProgress\"");
        json.Should().NotContain("\"status\":1");
    }
}
