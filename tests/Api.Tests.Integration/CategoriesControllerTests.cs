using System.Net;
using System.Net.Http.Json;
using System.Text;
using Api.Dtos.Categories;
using Domain.Categories;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Tests.Common;
using Tests.Data.Categories;
using Xunit;

namespace Api.Tests.Integration;

public sealed class CategoriesControllerTests(IntegrationTestWebFactory factory) : BaseIntegrationTest(factory)
{
    private readonly Category existingCategory = CategoriesTestData.Create("History");
    private bool databaseInitialized;

    public override async Task InitializeAsync()
    {
        await base.InitializeAsync();
        databaseInitialized = true;
        DbContext.Categories.Add(existingCategory);
        await DbContext.SaveChangesAsync();
    }

    [Fact]
    public async Task GetsExistingCategoryById()
    {
        using var response = await Client.GetAsync($"/categories/{existingCategory.Id.Value}");

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var category = await response.Content.ReadFromJsonAsync<CategoryDto>();
        category.Should().NotBeNull();
        category!.Id.Should().Be(existingCategory.Id.Value);
        category.Name.Should().Be(existingCategory.Name);
        category.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        category.CreatedAt.Should().BeCloseTo(existingCategory.CreatedAt, TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task ReturnsNotFoundForUnknownCategoryId()
    {
        var id = Guid.NewGuid();
        using var response = await Client.GetAsync($"/categories/{id}");

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be((int)HttpStatusCode.NotFound);
        problem.Detail.Should().Contain(id.ToString());
    }

    [Theory]
    [InlineData("00000000-0000-0000-0000-000000000000")]
    [InlineData("not-a-guid")]
    public async Task ReturnsValidationProblemForInvalidCategoryId(string id)
    {
        using var response = await Client.GetAsync($"/categories/{id}");

        await AssertValidationProblemAsync(response, "id");
    }

    [Fact]
    public async Task CreatesCategoryAndPersistsIt()
    {
        const string name = "Science";
        using var response = await Client.PostAsJsonAsync("/categories", new CreateCategoryDto(name));

        response.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await response.Content.ReadFromJsonAsync<CategoryDto>();
        created.Should().NotBeNull();
        created!.Id.Should().NotBeEmpty();
        created.Name.Should().Be(name);
        created.CreatedAt.Kind.Should().Be(DateTimeKind.Utc);
        (response.Headers.Location?.AbsolutePath).Should().Be($"/categories/{created.Id}");

        var id = new CategoryId(created.Id);
        var stored = await DbContext.Categories.AsNoTracking().SingleAsync(category => category.Id == id);
        stored.Name.Should().Be(name);
        stored.CreatedAt.Should().BeCloseTo(created.CreatedAt, TimeSpan.FromMicroseconds(1));
    }

    [Fact]
    public async Task ReturnsConflictForExistingName()
    {
        using var response = await Client.PostAsJsonAsync(
            "/categories", new CreateCategoryDto(existingCategory.Name));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem!.Status.Should().Be((int)HttpStatusCode.Conflict);
        (await DbContext.Categories.CountAsync(category => category.Name == existingCategory.Name))
            .Should().Be(1);
    }

    [Fact]
    public async Task CreatesOnlyOneCategoryWhenRequestsUseTheSameNameConcurrently()
    {
        const string name = "Geography";
        var request = new CreateCategoryDto(name);
        var first = Client.PostAsJsonAsync("/categories", request);
        var second = Client.PostAsJsonAsync("/categories", request);

        await Task.WhenAll(first, second);
        using var firstResponse = await first;
        using var secondResponse = await second;

        new[] { firstResponse.StatusCode, secondResponse.StatusCode }
            .Should().BeEquivalentTo(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
        (await DbContext.Categories.CountAsync(category => category.Name == name)).Should().Be(1);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"name":"   "}""")]
    public async Task ReturnsValidationProblemForMissingOrBlankName(string json)
    {
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await Client.PostAsync("/categories", content);

        await AssertValidationProblemAsync(response, nameof(CreateCategoryDto.Name));
        (await DbContext.Categories.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task ReturnsValidationProblemWhenCommandNameExceedsMaximumLength()
    {
        var request = new CreateCategoryDto(new string('a', 256));
        using var response = await Client.PostAsJsonAsync("/categories", request);

        await AssertValidationProblemAsync(response, nameof(CreateCategoryDto.Name));
        (await DbContext.Categories.CountAsync()).Should().Be(1);
    }

    private static async Task AssertValidationProblemAsync(HttpResponseMessage response, string propertyName)
    {
        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (response.Content.Headers.ContentType?.MediaType).Should().Be("application/problem+json");
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemDetails>();
        problem.Should().NotBeNull();
        problem!.Status.Should().Be((int)HttpStatusCode.BadRequest);
        problem.Errors.Should().ContainKey(propertyName);
    }

    public override async Task DisposeAsync()
    {
        try
        {
            if (databaseInitialized)
            {
                await DbContext.Categories.ExecuteDeleteAsync();
            }
        }
        finally
        {
            await base.DisposeAsync();
        }
    }
}
