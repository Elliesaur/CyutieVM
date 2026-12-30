namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Does the work of <see cref="Task.WhenAll{TResult}(IEnumerable{Task{TResult}})" /> with results in an engine
///     array.
/// </summary>
internal sealed class CustomTaskResults<T>
{
    private readonly List<Task<T>> _tasks;
    private readonly TaskCompletionSource<T[]> _source = new();

    private CustomTaskResults(List<Task<T>> tasks)
    {
        _tasks = tasks;
    }

    public static Task<T[]> WhenAll(IEnumerable<Task<T>> tasks)
    {
        if (tasks is null) throw new ArgumentNullException(nameof(tasks));

        // Waits on plain tasks because this routine replaces the framework's wait over results.
        var results = new CustomTaskResults<T>(new List<Task<T>>(tasks));
        Task.WhenAll((IEnumerable<Task>)results._tasks).ContinueWith(results.Complete, CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

        return results._source.Task;
    }

    public static Task<T[]> WhenAll(params Task<T>[] tasks)
    {
        return WhenAll((IEnumerable<Task<T>>)tasks);
    }

    // Reading the tasks in order keeps the faults in that order. Any fault wins over a cancellation as in the
    // framework.
    private void Complete(Task _)
    {
        List<Exception>? faults = null;
        Task<T>? canceled = null;
        var values = new T[_tasks.Count];
        for (var at = 0; at < values.Length; at++)
        {
            var task = _tasks[at];
            if (task.IsFaulted) (faults ??= []).AddRange(task.Exception!.InnerExceptions);
            else if (task.IsCanceled) canceled ??= task;
            else values[at] = task.Result;
        }

        if (faults is not null) _source.SetException(faults);
        else if (canceled is not null) _source.SetCanceled(TokenOf(canceled));
        else _source.SetResult(values);
    }

    private static CancellationToken TokenOf(Task canceled)
    {
        try
        {
            canceled.GetAwaiter().GetResult();
        }
        catch (OperationCanceledException exception)
        {
            return exception.CancellationToken;
        }

        return CancellationToken.None;
    }
}
