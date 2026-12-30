using Api.Dtos.Quizzes;
using Api.Modules.Errors;
using Application.Common.Interfaces.Queries;
using Application.Quizzes.Commands;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using Domain.Quizzes.Editor;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("quizzes/{quizId}/images")]
public sealed class QuizImagesController(
    IQuizImageQueries queries, ISender sender, ILogger<QuizImagesController> logger)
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

    [HttpPost, RequestSizeLimit(QuizLimits.ImageRequestBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<QuizImageDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> UploadImage(
        [FromRoute] Guid quizId,
        [FromForm] UploadQuizImageForm request,
        CancellationToken cancellationToken)
    {
        if (request.File is not { } file)
        {
            ModelState.AddModelError("file", "An image file is required.");
            return ValidationProblem(ModelState);
        }

        await using var content = file.OpenReadStream();
        var command = new UploadQuizImageCommand(quizId, file.FileName, file.Length, content);
        var result = await sender.Send(command, cancellationToken);

        return result.Match<IActionResult>(
            Right: image => StatusCode(StatusCodes.Status201Created, QuizImageDto.FromDomainModel(image)),
            Left: error => error.ToObjectResult(logger));
    }

    [HttpPut("{imageId}"), RequestSizeLimit(QuizLimits.ImageRequestBytes)]
    [Consumes("multipart/form-data")]
    [ProducesResponseType<QuizImageDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Replace(
        [FromRoute] Guid quizId,
        [FromRoute] Guid imageId,
        [FromForm] UploadQuizImageForm request,
        CancellationToken cancellationToken)
    {
        if (request.File is not { } file)
        {
            ModelState.AddModelError("file", "An image file is required.");
            return ValidationProblem(ModelState);
        }

        await using var content = file.OpenReadStream();
        var result = await sender.Send(new ReplaceQuizImageCommand(
            quizId, imageId, file.FileName, file.Length, content), cancellationToken);

        return result.Match<IActionResult>(
            Right: image => Ok(QuizImageDto.FromDomainModel(image)),
            Left: error => error.ToObjectResult(logger));
    }

    [HttpDelete("{imageId}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete(
        [FromRoute] Guid quizId, [FromRoute] Guid imageId, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteQuizImageCommand(quizId, imageId), cancellationToken);

        return result.Match<IActionResult>(
            Right: _ => NoContent(),
            Left: error => error.ToObjectResult(logger));
    }

    private void ValidateQuizId(Guid quizId)
    {
        if (quizId == Guid.Empty)
        {
            ModelState.AddModelError(nameof(quizId), "Quiz ID must not be empty.");
        }
    }
}
