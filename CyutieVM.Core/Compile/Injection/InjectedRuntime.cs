using AsmResolver.DotNet;
using CyutieVM.Core.Generate.Emit;

namespace CyutieVM.Core.Compile.Injection;

/// <summary>Represents the members of the injected runtime copy that a written module's emitted code calls.</summary>
internal sealed record InjectedRuntime
{
    /// <summary>Gets the generated engine's entry points or <c>null</c> when this build wrote none.</summary>
    public EngineApis? Engine { get; init; }

    public TypeDefinition? CallDelegate { get; init; }

    public MethodDefinition? CallConstructor { get; init; }

    /// <summary>Gets the host boundary an emitted thunk receives.</summary>
    public TypeDefinition? Port { get; init; }

    /// <summary>Gets the boundary's register to host conversion.</summary>
    public MethodDefinition? In { get; init; }

    /// <summary>Gets the boundary's host to register conversion.</summary>
    public MethodDefinition? Out { get; init; }

    /// <summary>Gets the entry an interleaved build calls or <c>null</c> when this build runs at depth.</summary>
    public MethodDefinition? VariantEntry { get; init; }

    /// <summary>Gets what an interleaved library starts from or <c>null</c> when this build is not one.</summary>
    public MethodDefinition? VariantStartHost { get; init; }

    /// <summary>Gets the method through which an interleaved library's exported methods are entered.</summary>
    public MethodDefinition? VariantEnterHost { get; init; }

    /// <summary>Gets the delegate through which a generated shape is passed to the variant.</summary>
    public TypeDefinition? ShapeRunDelegate { get; init; }

    public MethodDefinition? ShapeRunConstructor { get; init; }

    /// <summary>Gets the entry a build with depth calls or <c>null</c> when this build has none.</summary>
    public MethodDefinition? DepthEntry { get; init; }

    /// <summary>Gets what a wrapper at a level calls or <c>null</c> when this build placed nothing.</summary>
    public MethodDefinition? LevelEntry { get; init; }

    /// <summary>Gets what a host call out of the blob calls to reach a level or <c>null</c> without one.</summary>
    public MethodDefinition? LevelEntryFlat { get; init; }

    /// <summary>Gets the entry a build with depth and a placed level calls or <c>null</c> without both.</summary>
    public MethodDefinition? DepthAndLevelEntry { get; init; }

    /// <summary>Gets the entry a build that placed a level calls or <c>null</c> when it placed none.</summary>
    public MethodDefinition? LevelStart { get; init; }

    public MethodDefinition? ShapeHostCall { get; init; }

    public InjectedGuardReport Guards { get; init; } =
        new() { RemovedCount = 0, RemainingRaises = [] };

    /// <summary>Gets a line for each rewrite and finding of the emitted engine shaping.</summary>
    public IReadOnlyList<string> Rewrites { get; init; } = [];

    /// <summary>Gets the raise a body that ships as IL calls or <c>null</c> when none does.</summary>
    public MethodDefinition? Raise { get; init; }

    /// <summary>Gets the cell read a body that ships as IL calls or <c>null</c> when none does.</summary>
    public MethodDefinition? Peek { get; init; }

    /// <summary>Gets the cell write a body that ships as IL calls or <c>null</c> when none does.</summary>
    public MethodDefinition? Poke { get; init; }

    /// <summary>Gets the host call a body that ships as IL makes or <c>null</c> when none does.</summary>
    public MethodDefinition? CrossWords { get; init; }

    /// <summary>Gets the host type that represents a dissolved state machine where a program has one.</summary>
    public TypeDefinition? StateMachineHolder { get; init; }

    public MethodDefinition? StateMachineHolderCtor { get; init; }

    /// <summary>Gets the holder's resumption. Only the framework calls it.</summary>
    public MethodDefinition? ResumeStateMachine { get; init; }

    /// <summary>Gets the holder's callback for a moved box. Nothing in the copy calls it.</summary>
    public MethodDefinition? RehomeStateMachine { get; init; }

    /// <summary>Gets the host type that represents a dissolved value task source passed to the host.</summary>
    public TypeDefinition? ValueTaskSourceHolder { get; init; }

    public MethodDefinition? ValueTaskSourceHolderCtor { get; init; }

    /// <summary>Gets the holder's members that only the framework calls.</summary>
    public IReadOnlyList<MethodDefinition> ValueTaskSourceMembers { get; init; } = [];

    public MethodDefinition? RegisterCalcs { get; init; }

    /// <summary>Gets the call that sets up a collected heap for the variant about to start.</summary>
    public MethodDefinition? ArmCollection { get; init; }

    /// <summary>
    ///     Gets the unmasking method through which a build bound to a clean process reads its key material.
    /// </summary>
    public MethodDefinition? UnmaskKey { get; init; }

    /// <summary>Gets the method that an artifact set to stop loudly calls at its entry.</summary>
    public MethodDefinition? RefuseInstrumentation { get; init; }

    /// <summary>Gets the binding this build masks its material under or <c>null</c> where it binds none.</summary>
    public BoundKeyBytes? Binding { get; init; }

    /// <summary>Gets whether the emitted engine bound the material it recovers its own seed from.</summary>
    public bool EngineBound { get; init; }

    public MethodDefinition? EnterCalc { get; init; }

    /// <summary>Gets the injected copies of the offloaded calcs in the order the build named them.</summary>
    public IReadOnlyList<MethodDefinition> OffloadedCalcs { get; init; } = [];

    /// <summary>Gets every method a written module calls.</summary>
    public IReadOnlyList<MethodDefinition> Roots
    {
        get
        {
            List<MethodDefinition> roots = [];
            if (CallConstructor is not null) roots.AddRange([CallConstructor, In!, Out!]);

            if (VariantEntry is not null)
                roots.AddRange([VariantEntry, ShapeRunConstructor!, ShapeHostCall!]);

            if (VariantStartHost is not null)
                roots.AddRange([VariantStartHost, ShapeRunConstructor!, ShapeHostCall!]);

            if (VariantEnterHost is not null) roots.Add(VariantEnterHost);

            // This is small enough to be spliced away and must be listed as a root.
            if (LevelEntryFlat is not null) roots.Add(LevelEntryFlat);

            // A depth build needs the generated shapes and their host call boundary.
            if (DepthEntry is not null)
                roots.AddRange([DepthEntry, ShapeRunConstructor!, ShapeHostCall!]);

            if (DepthAndLevelEntry is not null) roots.Add(DepthAndLevelEntry);

            if (LevelEntry is not null) roots.Add(LevelEntry);
            if (LevelStart is not null) roots.Add(LevelStart);

            // Only untyped bodies call Raise.
            if (Raise is not null) roots.Add(Raise);

            // The runtime reaches Peek and Poke only through the interpreter. A build that never enters its blob would
            // drop them.
            if (Peek is not null) roots.AddRange([Peek, Poke!]);

            if (CrossWords is not null) roots.Add(CrossWords);

            // The framework calls the other two methods through an interface. A walk of direct calls would miss them.
            if (StateMachineHolderCtor is not null)
                roots.AddRange([StateMachineHolderCtor, ResumeStateMachine!, RehomeStateMachine!]);

            // The framework also calls these members through an interface.
            if (ValueTaskSourceHolderCtor is not null)
            {
                roots.Add(ValueTaskSourceHolderCtor);
                roots.AddRange(ValueTaskSourceMembers);
            }

            if (RegisterCalcs is not null) roots.AddRange([RegisterCalcs, EnterCalc!]);

            // Only the stub calls this. It sets up the heap before the variant starts.
            if (ArmCollection is not null) roots.Add(ArmCollection);

            // Only the stub calls these two.
            if (UnmaskKey is not null) roots.Add(UnmaskKey);
            if (RefuseInstrumentation is not null) roots.Add(RefuseInstrumentation);

            return roots;
        }
    }

    /// <summary>Gets the types a written module refers to even when no body reaches them.</summary>
    public IReadOnlyList<TypeDefinition> RootTypes
    {
        get
        {
            if (CallDelegate is null) return [];

            return StateMachineHolder is null
                ? [CallDelegate, Port!]
                : [CallDelegate, Port!, StateMachineHolder];
        }
    }
}
