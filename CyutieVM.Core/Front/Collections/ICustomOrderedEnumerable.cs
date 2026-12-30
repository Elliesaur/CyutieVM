namespace CyutieVM.Core.Front.Collections;

/// <summary>Replaces the framework's ordered sequence interface for a program struct.</summary>
internal interface ICustomOrderedEnumerable<T> : ICustomEnumerable<T>
{
    /// <summary>Returns a new ordering that breaks ties by one more key.</summary>
    ICustomOrderedEnumerable<T> Then(ICustomOrderLevel<T> level);
}
