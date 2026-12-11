using System.Net;
using Domain.Categories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Tests.Data.Categories;
using Xunit;

namespace Api.Tests.Integration;

public sealed class ApiStartupTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category category = CategoriesTestData.Create("History");
    private bool categoryWasSeeded;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        DbContext.Categories.Add(category);
        await DbContext.SaveChangesAsync();
        categoryWasSeeded = true;
    }

    [Fact]
    public async Task StartsApiAndAppliesInitialMigrationToPostgreSql()
    {
        // Arrange
        // InitializeAsync starts the API and seeds a category.

        // Act
        using var response = await Client.GetAsync("/openapi/v1.json");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await DbContext.Database.GetAppliedMigrationsAsync())
            .Should().Contain(migration => migration.EndsWith("_Initial", StringComparison.Ordinal));
        var storedCategory = await DbContext.Categories.AsNoTracking()
            .SingleAsync(item => item.Id == category.Id);
        storedCategory.Name.Should().Be(category.Name);
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (categoryWasSeeded)
            {
                DbContext.Categories.Remove(category);
                await DbContext.SaveChangesAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}
