using MediatR;

namespace Application.Administration;

public sealed record UpdateSettings(SettingsInput Input) : IRequest;

public sealed class SettingsCommands(ISettingsService settings) :
    IRequestHandler<UpdateSettings>
{
    public Task Handle(UpdateSettings request, CancellationToken token)
        => settings.SaveAsync(request.Input, token);
}
