namespace Earshot.Core.Media;

/// <summary>
/// Picks who is in charge: the first available controller in order of priority.
/// Normally that means the player bridge and, if no player is connected to it, the Windows media controls.
/// </summary>
public sealed class MediaRouter : IMediaController
{
    private readonly IReadOnlyList<IMediaController> _controllers;

    public MediaRouter(params IReadOnlyList<IMediaController> controllers)
    {
        _controllers = controllers;
        foreach (var controller in controllers)
        {
            controller.Changed += () => Changed?.Invoke();
        }
    }

    public event Action? Changed;

    public bool IsAvailable => Active is not null;

    public MediaSnapshot Current => Active?.Current ?? MediaSnapshot.Empty;

    private IMediaController? Active => _controllers.FirstOrDefault(c => c.IsAvailable);

    public Task ExecuteAsync(MediaCommand command) => Active?.ExecuteAsync(command) ?? Task.CompletedTask;
}
