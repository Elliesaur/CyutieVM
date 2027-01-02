using System.Globalization;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.ExceptionHandling;
using CyutieVM.Core.Compile.Inlining;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Generate.Forms;

namespace CyutieVM.Core.Compile;

// The views that record what one method's compile reads of its pass. A later pass reuses the compile if every lookup
// still holds.
internal sealed partial class Compiler
{
    private PassSources Sources(
        CalleeResolution callees,
        IReadOnlySet<int> holes,
        IReadOnlySet<int> additionalEntries,
        IReadOnlyList<MethodDefinition> bodies,
        InlinePolicy? inlining)
    {
        return new PassSources
        {
            Print = Print(inlining),
            SharedObjects = [_options, _engine.Described, _engine.Accepts.HolderTypes],
            Callees = callees,
            TypeShapes = _typeShapes,
            ObjectShapes = _objectShapes,
            Outbound = _outboundInternalCallees,
            PlacedMethods = _placedAtALevel,
            HostEntered = _hostEnteredMethods,
            Statics = _statics,
            Engine = _engine,
            ExceptionTypes = _exceptionTypes,
            Conventions = _conventionPlan,
            Inlining = inlining,
            ConcreteReturns = _concreteReturns,
            ConcreteFields = _concreteFields,
            Bodies = [.. bodies.Select((body, at) => holes.Contains(at) ? null : body)],
            AdditionalEntries = additionalEntries,
            Calls = _callBodies,
            ImplementationSlotOf = InterfaceImplementations.For(_objectShapes, callees.SlotOf),
            ImplementationSlotUnlessPlaced = InterfaceImplementations.For(_objectShapes, callees.GetSlot)
        };
    }

    private string Print(InlinePolicy? inlining)
    {
        var accepts = _engine.Accepts;

        return string.Join(
            "\n",
            "faults " + Canonical.Of(_faults),
            "specialized " + SpecializedText(),
            "unlock " + _secretUnlock?.FullName,
            "digits " + _digitRoutine?.FullName + " " + _signedDigitRoutine?.FullName,
            "literals " + _literalLaying?.FullName + " " + accepts.WritesRunsAtOpen,
            "filters " + _programRunsFilters,
            "inlines " + (inlining is not null),
            "accepts " + accepts.MethodWithoutProgram + " " + accepts.WordBody + " "
            + accepts.UnprovenRefCanLeave + " " + accepts.AddressCheckRaises,
            "frames " + accepts.CollectorReadsFrames,
            "families " + _engine.Numbering?.Tags?.Print);
    }

    private string SpecializedText()
    {
        var clones = _specializedTypes.Clones;
        if (clones.Count == 0 && _specializedTypes.Shapes.Count == 0 && _specializedTypes.DissolvedOpenTypes.Count == 0)
            return "none";

        return string.Join(
            "\n",
            Canonical.Of(clones),
            Canonical.Of(_specializedTypes.Shapes),
            Canonical.Of(_specializedTypes.DissolvedOpenTypes.Select(type => type.FullName).Order(StringComparer.Ordinal)),
            string.Join(
                "\n",
                clones.Values.SelectMany(clone => clone.Methods).Select(Canonical.BodyOf).Order(StringComparer.Ordinal)));
    }

    private StaticLayout StaticsFor(MethodRun run)
    {
        return run.Reads is { } reads ? _statics.Reading(reads) : _statics;
    }

    private IReadOnlyDictionary<int, TypeShape> TypeShapesFor(MethodRun run)
    {
        return run.Reads is { } reads
            ? new ReadDictionary<int, TypeShape>(reads, static sources => sources.TypeShapes, Canonical.OfCached)
            : _typeShapes;
    }

    private IReadOnlyDictionary<TypeDefinition, TypeShape> ObjectShapesFor(MethodRun run)
    {
        return run.Reads is { } reads
            ? new ReadDictionary<TypeDefinition, TypeShape>(reads, static sources => sources.ObjectShapes, Canonical.OfCached)
            : _objectShapes;
    }

    private static IReadOnlySet<MethodDefinition> SetFor(
        MethodRun run, IReadOnlySet<MethodDefinition> set, Func<PassSources, IReadOnlySet<MethodDefinition>> source)
    {
        return run.Reads is { } reads ? new ReadSet(reads, source) : set;
    }

    private ConventionPlan? ConventionsFor(MethodRun run)
    {
        return run.Reads is { } reads ? _conventionPlan?.Reading(reads) : _conventionPlan;
    }

    private ExceptionTypeTable? ExceptionTypesFor(MethodRun run)
    {
        return run.Reads is { } reads ? _exceptionTypes?.Reading(reads) : _exceptionTypes;
    }

    private static InlinePolicy? InliningFor(MethodRun run, InlinePolicy? inlining)
    {
        return run.Reads is { } reads ? inlining?.Reading(reads) : inlining;
    }

    private IFormGeometry GeometryFor(MethodRun run, StaticLayout statics, CallConvention? convention)
    {
        var geometry = _engine.GeometryOf(statics, convention, run.Numberings.Kinds);

        if (run.Reads is not { } reads) return geometry;

        Func<PassSources, StaticLayout> staticsOf = ReferenceEquals(statics, _statics)
            ? static sources => sources.Statics
            : _ => statics;

        return new ReadGeometry(reads, geometry, convention, staticsOf);
    }

    private static Func<IMethodDescriptor, int?> SlotsFor(
        MethodRun run, Func<IMethodDescriptor, int?> slotOf, bool unlessPlaced)
    {
        if (run.Reads is not { } reads) return slotOf;

        return unlessPlaced
            ? descriptor => reads.Read(sources => sources.Callees.GetSlot(descriptor))
            : descriptor => reads.Read(sources => sources.Callees.SlotOf(descriptor));
    }

    private static Func<int, int> NumbersFor(MethodRun run, Func<int, int> numbers, Func<PassSources, Func<int, int>> source)
    {
        if (run.Reads is not { } reads) return numbers;

        return at => reads.Read(sources => source(sources)(at));
    }

    private Func<int, long>? PathValuesFor(MethodRun run)
    {
        if (PathValueOf is not { } pathValueOf) return null;
        if (run.Reads is not { } reads) return pathValueOf;

        return id => reads.Read(
            sources => sources.PathValueOf?.Invoke(id) ?? 0,
            static value => value.ToString(CultureInfo.InvariantCulture));
    }

    private CallResultType ResultTypesFor(MethodRun run)
    {
        if (run.Reads is not { } reads)
            return (callee, dispatches, receiver) =>
                ConcreteReturns.ResultTypeOf(_callBodies, _concreteReturns, callee, dispatches, receiver);

        return (callee, dispatches, receiver) => reads.Read(sources =>
            ConcreteReturns.ResultTypeOf(sources.Calls, sources.ConcreteReturns, callee, dispatches, receiver));
    }

    private Func<FieldDefinition, int?> FieldTypesFor(MethodRun run)
    {
        if (run.Reads is not { } reads)
            return field => _concreteFields.TryGetValue(field, out var typeId) ? typeId : null;

        return field => reads.Read(
            sources => sources.ConcreteFields.TryGetValue(field, out var typeId) ? typeId : (int?)null);
    }
}
