using AsmResolver.DotNet;
using CyutieVM.Core.Front.Generics;
using TypeShape = CyutieVM.Core.Compile.Layout.TypeShape;

namespace CyutieVM.Core.Front.Cil;

/// <summary>The methods and type layouts read from a whole module.</summary>
internal sealed record ModuleLift(
    IReadOnlyList<MethodDefinition> Methods,
    IReadOnlyDictionary<int, TypeShape> TypeShapes,
    IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes,
    IReadOnlyList<Instantiation> Instantiations,
    SpecializedTypes SpecializedTypes);
