namespace CyutieVM.Core.Front.Cil;

/// <summary>
///     The role of an entry into a state machine. Every machine has <c>Resume</c> and the other roles serve a value
///     task source.
/// </summary>
internal enum StateMachineEntryRole
{
    Resume = 0,

    TypedResult = 1,

    TypedStatus = 2,

    /// <summary>Subscribing to a typed value task source.</summary>
    TypedCompleted = 3,

    PlainResult = 4,

    PlainStatus = 5,

    /// <summary>Subscribing to a plain value task source.</summary>
    PlainCompleted = 6
}
