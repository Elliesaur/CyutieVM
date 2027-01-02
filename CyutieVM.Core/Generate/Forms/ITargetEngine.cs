using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Represents the engine one build targets and everything its lowering requires of that engine.</summary>
internal interface ITargetEngine
{
    /// <summary>Gets the engine's forms over a set without bounds yet.</summary>
    FormDescription Described { get; }

    FormCostTable Prices { get; }

    EngineAcceptance Accepts { get; }

    /// <summary>Gets whether this engine is emitted next to the program instead of cloned into the artifact.</summary>
    bool Emits { get; }

    /// <summary>
    ///     Gets the numbering of the named types or <see langword="null" /> if no form tells types apart.
    /// </summary>
    IdentityRegister? Numbering { get; }

    /// <summary>Gives the engine the types that share a base or an interface before anything is lowered.</summary>
    void Relate(Func<TypeFamilies> families);

    IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention);

    IFormGeometry GeometryOf(StaticLayout statics, CallConvention? convention, IdentityRegister? numbering);

    /// <summary>Returns the chosen forms over a set bounded by the lift. An artifact stores this set.</summary>
    FormDescription Fitted(ProgramFacts? measured, FaultChains faults, int hostCalls);

    /// <summary>Returns this engine again with its heap collected and the chosen forms unchanged.</summary>
    ITargetEngine Collecting(long taken);

    IMethodDescriptor EntryOf(EngineOutput realised);
}
