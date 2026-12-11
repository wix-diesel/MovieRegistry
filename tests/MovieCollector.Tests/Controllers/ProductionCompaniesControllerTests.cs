using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Moq;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Application.Interfaces;
using MovieRegistry.Catalog.API.Controllers;
using DotNext;

namespace MovieCollector.Tests.Controllers;

public class ProductionCompaniesControllerTests
{
    private readonly Mock<IProductionCompanyService> _mockService;
    private readonly ProductionCompaniesController _controller;

    public ProductionCompaniesControllerTests()
    {
        _mockService = new Mock<IProductionCompanyService>();
        _controller = new ProductionCompaniesController(_mockService.Object);
    }

    #region Get Tests

    [Fact]
    public async Task Get_WhenSuccessful_ReturnsOkWithProductionCompanies()
    {
        // Arrange
        var expected = new List<ProductionCompanyDTO>
        {
            new() { Id = 1, Name = "Warner Bros." },
            new() { Id = 2, Name = "Universal Pictures" }
        };
        var result = new Result<List<ProductionCompanyDTO>>(expected);
        _mockService
            .Setup(s => s.GetProductionCompanyDTOsAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Get();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(expected);
    }

    [Fact]
    public async Task Get_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var exception = new Exception("Database error");
        var result = new Result<List<ProductionCompanyDTO>>(exception);
        _mockService
            .Setup(s => s.GetProductionCompanyDTOsAsync())
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Get();

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Post Tests

    [Fact]
    public async Task Post_WhenSuccessful_ReturnsCreatedAtAction()
    {
        // Arrange
        var name = "Toho";
        var created = new ProductionCompanyDTO { Id = 1, Name = name };
        var result = new Result<ProductionCompanyDTO>(created);
        _mockService
            .Setup(s => s.AddProductionCompanyAsync(It.Is<ProductionCompanyDTO>(p => p.Name == name)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(name);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(created);
        createdResult.ActionName.Should().Be(nameof(ProductionCompaniesController.Get));
    }

    [Fact]
    public async Task Post_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var name = "Toho";
        var exception = new Exception("Duplicate company");
        var result = new Result<ProductionCompanyDTO>(exception);
        _mockService
            .Setup(s => s.AddProductionCompanyAsync(It.IsAny<ProductionCompanyDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Post(name);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Put Tests

    [Fact]
    public async Task Put_WhenSuccessful_ReturnsOkWithUpdatedCompany()
    {
        // Arrange
        var id = 1;
        var name = "Updated Company";
        var updated = new ProductionCompanyDTO { Id = id, Name = name };
        var result = new Result<ProductionCompanyDTO>(updated);
        _mockService
            .Setup(s => s.UpdateProductionCompanyAsync(It.Is<ProductionCompanyDTO>(p => p.Id == id && p.Name == name)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(id, name);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        okResult.Value.Should().BeEquivalentTo(updated);
    }

    [Fact]
    public async Task Put_WhenNotFound_ReturnsNotFound()
    {
        // Arrange
        var id = 999;
        var name = "Non-existent Company";
        var result = new Result<ProductionCompanyDTO>(new KeyNotFoundException());
        _mockService
            .Setup(s => s.UpdateProductionCompanyAsync(It.IsAny<ProductionCompanyDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(id, name);

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {id} is not found.");
    }

    [Fact]
    public async Task Put_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var id = 1;
        var name = "Updated Company";
        var exception = new Exception("Database error");
        var result = new Result<ProductionCompanyDTO>(exception);
        _mockService
            .Setup(s => s.UpdateProductionCompanyAsync(It.IsAny<ProductionCompanyDTO>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Put(id, name);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region Delete Tests

    [Fact]
    public async Task Delete_WhenSuccessful_ReturnsNoContent()
    {
        // Arrange
        var id = 1;
        var result = new Result<bool>(true);
        _mockService
            .Setup(s => s.DeleteProductionCompanyAsync(id))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(id);

        // Assert
        actionResult.Should().BeOfType<NoContentResult>();
    }

    [Fact]
    public async Task Delete_WhenNotFound_ReturnsNotFound()
    {
        // Arrange
        var id = 999;
        var result = new Result<bool>(new KeyNotFoundException());
        _mockService
            .Setup(s => s.DeleteProductionCompanyAsync(id))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(id);

        // Assert
        var notFoundResult = actionResult.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be($"Id {id} is not found.");
    }

    [Fact]
    public async Task Delete_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var id = 1;
        var exception = new Exception("Database error");
        var result = new Result<bool>(exception);
        _mockService
            .Setup(s => s.DeleteProductionCompanyAsync(id))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.Delete(id);

        // Assert
        var badRequestResult = actionResult.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception);
    }

    #endregion

    #region PostBulk Tests

    [Fact]
    public async Task PostBulk_WhenSuccessful_ReturnsCreatedAtAction()
    {
        // Arrange
        var names = new List<string> { "Warner Bros.", "Universal" };
        var created = new List<ProductionCompanyDTO>
        {
            new() { Id = 1, Name = "Warner Bros." },
            new() { Id = 2, Name = "Universal" }
        };
        var result = new Result<List<ProductionCompanyDTO>>(created);
        _mockService
            .Setup(s => s.AddProductionCompaniesAsync(It.Is<List<ProductionCompanyDTO>>(p => p.Count == 2)))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.PostBulk(names);

        // Assert
        var createdResult = actionResult.Result.Should().BeOfType<CreatedAtActionResult>().Subject;
        createdResult.Value.Should().BeEquivalentTo(created);
        createdResult.ActionName.Should().Be(nameof(ProductionCompaniesController.Get));
    }

    [Fact]
    public async Task PostBulk_WhenEmptyList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.PostBulk(new List<string>());

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task PostBulk_WhenNullList_ReturnsBadRequest()
    {
        // Act
        var actionResult = await _controller.PostBulk(null!);

        // Assert
        actionResult.Result.Should().BeOfType<BadRequestObjectResult>();
    }

    [Fact]
    public async Task PostBulk_WhenServiceFails_ReturnsBadRequest()
    {
        // Arrange
        var names = new List<string> { "Toho" };
        var exception = new Exception("Database error");
        var result = new Result<List<ProductionCompanyDTO>>(exception);
        _mockService
            .Setup(s => s.AddProductionCompaniesAsync(It.IsAny<List<ProductionCompanyDTO>>()))
            .ReturnsAsync(result);

        // Act
        var actionResult = await _controller.PostBulk(names);

        // Assert
        var badRequestResult = actionResult.Result.Should().BeOfType<BadRequestObjectResult>().Subject;
        badRequestResult.Value.Should().Be(exception.Message);
    }

    #endregion
}

