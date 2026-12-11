using System.Globalization;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using MovieRegistry.Catalog.API.Domain.Entities;
using MovieRegistry.Catalog.API.Infrastructures.Repository;

namespace MovieCollector.Tests.Repositories;

/// <summary>TMDB ID 未登録の人物の名前照合を検証する。</summary>
public class PersonsRepositoryTmdbLookupTests
{
    /// <summary>DB と .NET の不変カルチャで小文字化の結果が異なっても、同じ名前を照合できる。</summary>
    [Fact]
    public async Task FindPersonIdWithoutTmdbIdUsesDatabaseCaseMappingForBothNames()
    {
        var ct = TestContext.Current.CancellationToken;
        var culture = CultureInfo.GetCultureInfo("tr-TR");
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync(ct);
        connection.CreateFunction<string, string>("lower", value => value.ToLower(culture), isDeterministic: true);
        var options = new DbContextOptionsBuilder<MovieDbContext>().UseSqlite(connection).Options;
        await using var db = new MovieDbContext(options);
        await db.Database.EnsureCreatedAsync(ct);
        var person = new Person { Name = "ISABEL" };
        db.Persons.Add(person);
        await db.SaveChangesAsync(ct);
        var repository = new PersonsRepository(NullLogger<PersonsRepository>.Instance, db);

        Assert.Equal(person.Id, await repository.FindPersonIdWithoutTmdbIdAsync("Isabel", ct));
    }
}
