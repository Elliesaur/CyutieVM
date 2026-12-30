using System.Collections.Concurrent;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Compile.Scheduling;

/// <summary>What one compile pass decided for all its methods.</summary>
internal sealed class PassSources
{
    private readonly ConcurrentDictionary<MethodDefinition, string> _bodies = new(ReferenceEqualityComparer.Instance);

    /// <summary>Gets the facts the whole pass shares as text.</summary>
    public required string Print { get; init; }

    /// <summary>Gets the shared objects that two passes have in common only if they are the same instances.</summary>
    public required IReadOnlyList<object> SharedObjects { get; init; }

    public required CalleeResolution Callees { get; init; }

    public required IReadOnlyDictionary<int, TypeShape> TypeShapes { get; init; }

    public required IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapes { get; init; }

    /// <summary>Gets the methods the pass keeps as CLR code that a virtualized method may call.</summary>
    public required IReadOnlySet<MethodDefinition> Outbound { get; init; }

    public required IReadOnlySet<MethodDefinition> PlacedMethods { get; init; }

    public required IReadOnlySet<MethodDefinition> HostEntered { get; init; }

    public required StaticLayout Statics { get; init; }

    public required ITargetEngine Engine { get; init; }

    public required ExceptionTypeTable? ExceptionTypes { get; init; }

    public required ConventionPlan? Conventions { get; init; }

    public required InlinePolicy? Inlining { get; init; }

    public required IReadOnlyDictionary<MethodDefinition, int> ConcreteReturns { get; init; }

    public IReadOnlyDictionary<FieldDefinition, int> ConcreteFields { get; init; } = new Dictionary<FieldDefinition, int>();

    public required IReadOnlyList<MethodDefinition?> Bodies { get; init; }

    public required IReadOnlySet<int> AdditionalEntries { get; init; }

    public required CallBodies Calls { get; init; }

    public required Func<int, IMethodDescriptor, int?> ImplementationSlotOf { get; init; }

    /// <summary>
    ///     Gets the slot of the body with which a type implements a method. It is <c>null</c> for a method placed at a
    ///     level.
    /// </summary>
    public required Func<int, IMethodDescriptor, int?> ImplementationSlotUnlessPlaced { get; init; }

    public Func<int, int> ConventionIdOf { get; set; } = static id => id;

    public Func<int, int> ArgumentSlotsOf { get; set; } = static _ => CallConventionSelector.MaxArguments;

    public Func<int, long>? PathValueOf { get; set; }

    public string BodyOf(MethodDefinition? method)
    {
        return method is null ? "none" : _bodies.GetOrAdd(method, static one => Canonical.BodyOf(one));
    }

    public string NameOf(MethodDefinition? method)
    {
        return method is null ? "none" : method.FullName + "\n" + BodyOf(method);
    }
}
