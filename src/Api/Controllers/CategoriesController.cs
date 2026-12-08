using Api.Dtos.Categories;
using Api.Modules.Errors;
using Application.Categories.Commands;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("categories")]
public sealed class CategoriesController(ISender sender, ILogger<CategoriesController> logger)
    : ControllerBase
{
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
            Right: category => StatusCode(StatusCodes.Status201Created, CategoryDto.FromDomainModel(category)),
            Left: error => error.ToObjectResult(logger));
    }
}
