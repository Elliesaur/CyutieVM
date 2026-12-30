using System.Collections.ObjectModel;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>One form of one requirement. Both halves of it read the parameters it chooses.</summary>
internal interface IFormProvider
{
    Requirement Requirement { get; }

    /// <summary>Gets the name this form is chosen and recorded under.</summary>
    string Form { get; }

    /// <summary>Gets what a form above this one may rely on it for.</summary>
    IReadOnlyCollection<string> Capabilities { get; }

    /// <summary>Gets whether this form's reader is emitted once per slot of the variant.</summary>
    bool EmitsPerSlot { get; }

    IReadOnlyCollection<ENodeOp> PricedOperations { get; }

    IReadOnlyList<FormNeed> Requires { get; }

    /// <summary>Gets whether a build that names no form may pick this one.</summary>
    bool IsDrawn => true;

    FormChoice Choose(ulong seed, FormDescription chosenSoFar);

    /// <summary>Returns the locations where this form keeps values of its own.</summary>
    IReadOnlyList<InitialWord> Opens(FormParameters parameters)
    {
        return [];
    }

    IReadOnlyDictionary<ENodeOp, int> CostOf(FormParameters parameters)
    {
        return ReadOnlyDictionary<ENodeOp, int>.Empty;
    }

    void EmitReader(IEngineTarget target, EngineBuild build, FormParameters parameters);
}
