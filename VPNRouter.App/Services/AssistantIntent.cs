using VPNRouter.Core.Services;

namespace VPNRouter.App.Services;

internal sealed record AssistantIntent(string Control, bool? Desired = null, string? Application = null)
{
    internal static AssistantIntent? Parse(string goal) =>
        AssistantCommand.Parse(goal, AssistantApplicationTarget.IsKnownAppName) is { } command
            ? new(command.Control, command.Desired, command.Application) : null;
}
