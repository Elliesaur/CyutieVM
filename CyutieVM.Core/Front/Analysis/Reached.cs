using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Front.Analysis;

/// <summary>The kinds, arrays, classes and boxed structs that may reach one value.</summary>
internal sealed record Reached(
    ObjectKinds Kinds,
    Allocations<TypeSignature> Arrays,
    Allocations<TypeDefinition> Classes,
    Allocations<TypeDefinition> Boxes);
