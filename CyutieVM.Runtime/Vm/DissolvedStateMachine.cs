using System.Runtime.CompilerServices;
using CyutieVM.Core.Vm.TinyVm;

namespace CyutieVM.Core.Vm;

/// <summary>An async state machine of the blob in a form the host can store and resume.</summary>
public sealed class DissolvedStateMachine : IAsyncStateMachine
{
    private readonly long _object;
    private readonly int _resume;
    private readonly int _level;

    /// <summary>Initializes a new holder for one state machine owned by the blob.</summary>
    /// <param name="address">The object's address in the machine's own memory.</param>
    /// <param name="resume">The blob address the object's resumption begins at.</param>
    /// <param name="level">How many interpreters lie between that body and the variant.</param>
    public DissolvedStateMachine(long address, long resume, int level)
    {
        _object = address;
        _resume = (int)resume;
        _level = level;

        ShapeLibraryHost.Keep(address, level);
    }

    /// <inheritdoc />
    public void MoveNext()
    {
        ShapeLibraryHost.Resume(_resume, [_object], [typeof(long)], typeof(void), _level);
    }

    /// <inheritdoc />
    public void SetStateMachine(IAsyncStateMachine stateMachine)
    {
    }
}
