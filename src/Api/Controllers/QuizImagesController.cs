using Api.Dtos.Quizzes;
using Api.Modules.Errors;
using Application.Common.Interfaces.Queries;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("quizzes/{quizId}/images")]
public sealed class QuizImagesController(IQuizImageQueries queries, ILogger<QuizImagesController> logger)
    : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<QuizImageDto[]>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetAll([FromRoute] Guid quizId, CancellationToken cancellationToken)
    {
        ValidateQuizId(quizId);
        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var id = new QuizId(quizId);
        var images = await queries.GetAllAsync(id, cancellationToken);

        return images.Match<IActionResult>(
            Some: values => Ok(values.Select(QuizImageDto.FromDomainModel).ToArray()),
            None: () => new QuizNotFoundException(id).ToObjectResult(logger));
    }

    [HttpGet("{imageId}")]
    [ProducesResponseType<QuizImageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(
        [FromRoute] Guid quizId,
        [FromRoute] Guid imageId,
        CancellationToken cancellationToken)
    {
        ValidateQuizId(quizId);
        if (imageId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(imageId), "Image ID must not be empty.");
        }

        if (!ModelState.IsValid)
        {
            return ValidationProblem(ModelState);
        }

        var parentId = new QuizId(quizId);
        var id = new QuizImageId(imageId);
        var image = await queries.GetByIdAsync(parentId, id, cancellationToken);

        return image.Match<IActionResult>(
            Some: value => Ok(QuizImageDto.FromDomainModel(value)),
            None: () => new QuizImageNotFoundException(parentId, id).ToObjectResult(logger));
    }

    private void ValidateQuizId(Guid quizId)
    {
        if (quizId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(quizId), "Quiz ID must not be empty.");
        }
    }
}
