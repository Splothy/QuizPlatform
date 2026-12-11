using Api.Dtos.Quizzes;
using Api.Modules.Errors;
using Application.Common.Interfaces.Queries;
using Application.Quizzes.Commands;
using Application.Quizzes.Exceptions;
using Domain.Quizzes;
using MediatR;
using Microsoft.AspNetCore.Mvc;

namespace Api.Controllers;

[ApiController]
[Route("quizzes")]
public sealed class QuizzesController(
    ISender sender,
    IQuizQueries queries,
    ILogger<QuizzesController> logger) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<QuizListItemDto[]>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetAll(CancellationToken cancellationToken)
    {
        var quizzes = await queries.GetAllAsync(cancellationToken);
        return Ok(quizzes.Select(QuizListItemDto.FromDomainModel).ToArray());
    }

    [HttpGet("{id}")]
    [ProducesResponseType<QuizListItemDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        if (id == Guid.Empty)
        {
            ModelState.AddModelError(nameof(id), "Quiz ID must not be empty.");
            return ValidationProblem(ModelState);
        }

        var quizId = new QuizId(id);
        var quiz = await queries.GetByIdAsync(quizId, cancellationToken);

        return quiz.Match<IActionResult>(
            Some: value => Ok(QuizListItemDto.FromDomainModel(value)),
            None: () => new QuizNotFoundException(quizId).ToObjectResult(logger));
    }

    [HttpPut]
    [ProducesResponseType<QuizDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Update(
        [FromBody] UpdateQuizDto request,
        CancellationToken cancellationToken)
    {
        var result = await sender.Send(new UpdateQuizCommand(
            request.Id, request.Title, request.Description, request.CategoryIds, request.Settings?.ToDomainModel()),
            cancellationToken);

        return result.Match<IActionResult>(
            Right: quiz => Ok(QuizDto.FromDomainModel(quiz)),
            Left: error => error.ToObjectResult(logger));
    }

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
            Right: quiz => CreatedAtAction(
                nameof(GetById), new { id = quiz.Id.Value }, QuizDto.FromDomainModel(quiz)),
            Left: error => error.ToObjectResult(logger));
    }

    [HttpPost("{quizId}/images")]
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
        var file = request.File;
        if (file is null)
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

    [HttpDelete("{id}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ValidationProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status500InternalServerError)]
    public async Task<IActionResult> Delete([FromRoute] Guid id, CancellationToken cancellationToken)
    {
        var result = await sender.Send(new DeleteQuizCommand(id), cancellationToken);

        return result.Match<IActionResult>(
            Right: _ => NoContent(),
            Left: error => error.ToObjectResult(logger));
    }
}
