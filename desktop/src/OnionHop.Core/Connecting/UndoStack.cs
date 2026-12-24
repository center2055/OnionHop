namespace OnionHop.Core.Connecting;

/// <summary>How to take back everything a connection has changed, the last change first.</summary>
internal sealed class UndoStack(Action<string> log)
{
    private readonly Stack<(string What, Func<Task> Undo)> _steps = [];

    public void Push(string what, Func<Task> undo) => _steps.Push((what, undo));

    /// <summary>True: all of it is undone. A step that fails does not stop the next one.</summary>
    public async Task<bool> RunAsync()
    {
        var clean = true;
        while (_steps.TryPop(out var step))
        {
            try
            {
                await step.Undo().ConfigureAwait(false);
            }
            catch (Exception error)
            {
                clean = false;
                log($"Could not undo: {step.What}. {error.GetType().Name}: {error.Message}");
            }
        }

        return clean;
    }
}
