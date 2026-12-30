using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;

namespace CyutieVM.Core.Generate.Emit.Memory;

internal sealed class ClonedHeap
{
    public required TypeDefinition Heap { get; init; }

    public required TypeDefinition Current { get; init; }

    public required MethodDefinition Opens { get; init; }

    public required MethodDefinition Enters { get; init; }

    public required MethodDefinition Leaves { get; init; }

    public required MethodDefinition Takes { get; init; }

    public required MethodDefinition Limit { get; init; }

    public required MethodDefinition Opening { get; init; }

    public required MethodDefinition Reaches { get; init; }

    public required MethodDefinition Next { get; init; }

    public required MethodDefinition Sweeps { get; init; }

    public required MethodDefinition NextCleared { get; init; }

    public required MethodDefinition LayFrom { get; init; }

    public required MethodDefinition LayTo { get; init; }

    public required MethodDefinition Retain { get; init; }

    public required MethodDefinition Claims { get; init; }

    public required MethodDefinition Releases { get; init; }

    public required MethodDefinition StateCount { get; init; }

    public required MethodDefinition FakeFrameAt { get; init; }

    public required MethodDefinition Block { get; init; }

    public required MethodDefinition Parks { get; init; }

    public required MethodDefinition Unparks { get; init; }

    public required MethodDefinition Roots { get; init; }

    public TypeSignature HeapType => Heap.ToTypeSignature();

    public TypeSignature StateSignature => Current.ToTypeSignature();
}
