namespace CyutieVM.Core.Front.Collections;

/// <summary>
///     Wraps a program struct that is the result of a task. The host's task keeps the wrapper and the struct stays in
///     the engine.
/// </summary>
internal sealed class CustomTaskResult<T>
{
    public readonly T Value;

    public CustomTaskResult(T value)
    {
        Value = value;
    }
}
