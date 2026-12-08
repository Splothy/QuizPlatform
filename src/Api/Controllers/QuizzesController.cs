using Api.Dtos.Quizzes;
using Api.Modules.Errors;
using Application.Quizzes.Commands;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("quizzes")]
public sealed class QuizzesController(ISender sender, ILogger<QuizzesController> logger) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<QuizDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Create(
        [FromBody] CreateQuizDto request,
        CancellationToken cancellationToken)
    {
        var command = new CreateQuizCommand(
            request.Title, request.Description, request.CategoryIds, request.Settings?.ToDomainModel());
        var result = await sender.Send(command, cancellationToken);

        return result.Match<IActionResult>(
            Right: quiz => StatusCode(StatusCodes.Status201Created, QuizDto.FromDomainModel(quiz)),
            Left: error => error.ToObjectResult(logger));
    }
}
