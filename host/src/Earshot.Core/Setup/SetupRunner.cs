namespace Earshot.Core.Setup;

public enum SetupState
{
    Unknown,
    Done,
    Missing,
    Running,

    /// <summary>The user has to do something: press a button in a window, open a link, restart...</summary>
    NeedsUser,
    Failed,
}

/// <param name="Link">Page the user has to open, if any.</param>
public sealed record SetupOutcome(SetupState State, string Message, string? Link = null)
{
    public static SetupOutcome Done(string message) => new(SetupState.Done, message);
    public static SetupOutcome Missing(string message) => new(SetupState.Missing, message);
    public static SetupOutcome NeedsUser(string message, string? link = null) => new(SetupState.NeedsUser, message, link);
    public static SetupOutcome Failed(string message) => new(SetupState.Failed, message);
}

/// <summary>What a step is doing now. With a link when the user has to open a page meanwhile.</summary>
public delegate void SetupReport(string message, string? link = null);

/// <summary>One thing that has to be in place.</summary>
public interface ISetupStep
{
    string Id { get; }
    string Title { get; }

    /// <summary>What it would do, for the dry run.</summary>
    string Plan { get; }

    /// <summary>Looks, without changing anything.</summary>
    Task<SetupOutcome> CheckAsync(CancellationToken cancel);

    /// <summary>Does it. Called only when the check says it is missing.</summary>
    Task<SetupOutcome> RunAsync(SetupReport report, CancellationToken cancel);
}

public sealed record SetupStepStatus(string Id, string Title, string Plan, SetupState State, string Message, string? Link);

/// <summary>Checks and runs the setup steps, in order.</summary>
public sealed class SetupRunner(IReadOnlyList<ISetupStep> steps)
{
    private readonly Lock _lock = new();
    private readonly SemaphoreSlim _running = new(1);
    private readonly Dictionary<string, SetupOutcome> _outcomes = steps.ToDictionary(s => s.Id, _ => new SetupOutcome(SetupState.Unknown, ""));

    public bool IsRunning => _running.CurrentCount == 0;

    public IReadOnlyList<SetupStepStatus> Status
    {
        get
        {
            lock (_lock)
            {
                return steps.Select(s =>
                {
                    var outcome = _outcomes[s.Id];
                    return new SetupStepStatus(s.Id, s.Title, s.Plan, outcome.State, outcome.Message, outcome.Link);
                }).ToList();
            }
        }
    }

    public bool AllDone => Status.All(s => s.State == SetupState.Done);

    /// <summary>Looks at every step without changing anything.</summary>
    public async Task CheckAsync(CancellationToken cancel = default)
    {
        await _running.WaitAsync(cancel);
        try
        {
            foreach (var step in steps)
            {
                Set(step, await CheckStepAsync(step, cancel));
            }
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>What "Install everything" would do. Changes nothing.</summary>
    public async Task<IReadOnlyList<string>> DryRunAsync(CancellationToken cancel = default)
    {
        await CheckAsync(cancel);
        return Status
            .Select(s => s.State == SetupState.Done ? $"[ok]    {s.Title}: {s.Message}" : $"[to do] {s.Title}: {s.Plan}")
            .ToList();
    }

    /// <summary>Does everything that is missing. A failed step does not stop the ones that do not depend on it.</summary>
    public async Task RunAllAsync(CancellationToken cancel = default)
    {
        await _running.WaitAsync(cancel);
        try
        {
            foreach (var step in steps)
            {
                await RunStepAsync(step, cancel);
            }
        }
        finally
        {
            _running.Release();
        }
    }

    public async Task RunOneAsync(string id, CancellationToken cancel = default)
    {
        await _running.WaitAsync(cancel);
        try
        {
            if (steps.FirstOrDefault(s => s.Id == id) is { } step)
            {
                await RunStepAsync(step, cancel);
            }
        }
        finally
        {
            _running.Release();
        }
    }

    private async Task RunStepAsync(ISetupStep step, CancellationToken cancel)
    {
        var check = await CheckStepAsync(step, cancel);
        if (check.State == SetupState.Done)
        {
            Set(step, check);
            return;
        }
        Set(step, new SetupOutcome(SetupState.Running, "Starting"));
        try
        {
            Set(step, await step.RunAsync((message, link) => Set(step, new SetupOutcome(SetupState.Running, message, link)), cancel));
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Set(step, SetupOutcome.Failed(e.Message));
        }
    }

    private static async Task<SetupOutcome> CheckStepAsync(ISetupStep step, CancellationToken cancel)
    {
        try
        {
            return await step.CheckAsync(cancel);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return SetupOutcome.Failed(e.Message);
        }
    }

    private void Set(ISetupStep step, SetupOutcome outcome)
    {
        lock (_lock)
        {
            _outcomes[step.Id] = outcome;
        }
    }
}
