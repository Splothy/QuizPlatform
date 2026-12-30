using Api.Dtos.Categories;
using Api.Modules.Errors;
using Application.Categories.Commands;
using Application.Categories.Exceptions;
using Application.Common.Interfaces.Queries;
using Application.Quizzes.Editor;
using Domain.Accounts;
using Domain.Categories;
using MediatR;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("categories")]
public sealed class CategoriesController(
    ISender sender,
    ICategoryQueries queries,
    ILogger<CategoriesController> logger)
    : ControllerBase
{
    [AllowAnonymous, HttpGet("/api/categories")]
    public async Task<IActionResult> Public([FromServices] ILibraryQueries library,
        CancellationToken token) => Ok(await library.CategoriesAsync(token));

    [HttpGet]
    [ProducesResponseType<CategoryDetailsDto[]>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var categories = await queries.GetAllAsync(cancellationToken);
        return Ok(categories.Select(CategoryDetailsDto.FromDomainModel).ToArray());
    }

    [HttpGet("{id}")]
    [ProducesResponseType<CategoryDetailsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            ModelState.AddModelError(nameof(id), "Category ID must not be empty.");
            return ValidationProblem(ModelState);
        }

        var categoryId = new CategoryId(id);
        var category = await queries.GetByIdAsync(categoryId, cancellationToken);

        return category.Match<IActionResult>(
            Some: value => Ok(CategoryDetailsDto.FromDomainModel(value)),
            None: () => new CategoryNotFoundException(categoryId).ToObjectResult(logger));
    }

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpPost]
    [ProducesResponseType<CategoryDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Create(
        [FromBody] CreateCategoryDto request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new CreateCategoryCommand(request.Name), cancellationToken);

        return result.Match<IActionResult>(
            Right: category => CreatedAtAction(
                nameof(GetById), new { id = category.Id.Value }, CategoryDto.FromDomainModel(category)),
            Left: error => error.ToObjectResult(logger));
    }

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpPut("{id}")]
    [ProducesResponseType<CategoryDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Update(
        [FromRoute] Guid id,
        [FromBody] UpdateCategoryDto request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateCategoryCommand(id, request.Name), cancellationToken);

        return result.Match<IActionResult>(
            Right: category => Ok(CategoryDto.FromDomainModel(category)),
            Left: error => error.ToObjectResult(logger));
    }

    [Authorize(Roles = AccountRoles.Administrators)]
    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete([FromRoute] Guid id, [FromQuery] Guid? replacementId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteCategoryCommand(id, replacementId), cancellationToken);

        return result.Match<IActionResult>(
            Right: _ => NoContent(),
            Left: error => error.ToObjectResult(logger));
    }
}
