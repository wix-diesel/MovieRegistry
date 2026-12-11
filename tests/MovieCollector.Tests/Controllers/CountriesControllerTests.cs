using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using MovieRegistry.Catalog.API.Application.DTOs;
using MovieRegistry.Catalog.API.Controllers;
using MovieRegistry.Catalog.API.Domain;

namespace MovieCollector.Tests.Controllers;

public class CountriesControllerTests
{
    private readonly CountryInfoProvider _countryInfoProvider;
    private readonly CountriesController _controller;

    public CountriesControllerTests()
    {
        _countryInfoProvider = new CountryInfoProvider();
        _controller = new CountriesController(_countryInfoProvider);
    }

    #region Get Tests

    [Fact]
    public void Get_ReturnsOkWithAllCountries()
    {
        // Act
        var actionResult = _controller.Get();

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var countries = okResult.Value.Should().BeAssignableTo<IEnumerable<CountryDTO>>().Subject.ToList();
        countries.Should().NotBeEmpty();
        countries.Should().AllSatisfy(c =>
        {
            c.IsoCode.Should().NotBeNullOrEmpty();
            c.Name.Should().NotBeNullOrEmpty();
        });
    }

    [Fact]
    public void Get_WithPagination_ReturnsCorrectSubset()
    {
        // Arrange
        var all = _countryInfoProvider.GetAll();

        // Act
        var actionResult = _controller.Get(skip: 0, take: 5);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var countries = okResult.Value.Should().BeAssignableTo<IEnumerable<CountryDTO>>().Subject.ToList();
        countries.Should().HaveCount(5);
    }

    [Fact]
    public void Get_ContainsJapan()
    {
        // Act
        var actionResult = _controller.Get(skip: 0, take: 100);

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var countries = okResult.Value.Should().BeAssignableTo<IEnumerable<CountryDTO>>().Subject.ToList();
        countries.Should().Contain(c => c.IsoCode == "JP" && c.Name == "日本");
    }

    #endregion

    #region GetByIso Tests

    [Fact]
    public void GetByIso_WhenCountryExists_ReturnsOkWithCorrectName()
    {
        // Act
        var actionResult = _controller.GetByIso("JP");

        // Assert
        var okResult = actionResult.Result.Should().BeOfType<OkObjectResult>().Subject;
        var country = okResult.Value.Should().BeOfType<CountryDTO>().Subject;
        country.IsoCode.Should().Be("JP");
        country.Name.Should().Be("日本");
    }

    [Fact]
    public void GetByIso_IsCaseInsensitive()
    {
        // Act
        var actionResult = _controller.GetByIso("jp");

        // Assert
        actionResult.Result.Should().BeOfType<OkObjectResult>();
    }

    [Fact]
    public void GetByIso_WhenCountryNotFound_ReturnsNotFound()
    {
        // Act
        var actionResult = _controller.GetByIso("XX");

        // Assert
        var notFoundResult = actionResult.Result.Should().BeOfType<NotFoundObjectResult>().Subject;
        notFoundResult.Value.Should().Be("IsoCode XX is not found.");
    }

    #endregion
}
