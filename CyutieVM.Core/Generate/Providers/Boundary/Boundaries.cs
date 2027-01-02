using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.Identity;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;
using CyutieVM.Core.Vm;
using CyutieVM.Core.Vm.Syscalls;

namespace CyutieVM.Core.Generate.Providers.Boundary;

/// <summary>Names what every Boundary form publishes and the services the host provides to a program.</summary>
internal static class Boundaries
{
    public const string ConvertsValues = "crosses-values";

    public const string HostServices = "host-services";

    /// <summary>The name under which the Store form publishes reading and writing one location.</summary>
    public const string AddressableLocations = "addressable-locations";

    /// <summary>The name under which the Activation form publishes entering and leaving an activation.</summary>
    public const string ActivationRecords = "activation-records";

    public const string HostCallsNamed = "host-calls-named";

    public const string ValuesConverted = "values-converted";

    /// <summary>The number of bits in the number that the host uses to identify one host object.</summary>
    public const string StoredBits = "carried-bits";

    /// <summary>The value that number is folded by. A stored value then differs from the ordinal.</summary>
    public const string StoredFold = "carried-fold";

    /// <summary>The number of bits that number is rotated by within its own run. Zero means no rotation.</summary>
    public const string StoredRotation = "carried-turn";

    /// <summary>The number of host objects this form stores separately.</summary>
    public const string ReferencesStored = "references-carried";

    public const string MakesFault = "makes-a-fault";

    public const string FloatingArithmetic = "floating-arithmetic";

    public const string InitialisesOnce = "initialises-once";

    public const string TestsType = "tests-a-type";

    public const string BoxesValue = "boxes-a-value";

    public const string ReadsBox = "reads-a-box";

    public const string MakesArray = "makes-an-array";

    public const string TextLength = "text-length";

    /// <summary>The host's own construction of a string from a run of this engine.</summary>
    public const string TextOut = "text-out";

    /// <summary>The host's own construction of a string from sealed letters and the key of them.</summary>
    public const string OpensText = "opens-a-text";

    /// <summary>The host's own read of a string into a run of this engine.</summary>
    public const string TextIn = "text-in";

    /// <summary>The host's own binding of a region guarded by a secret.</summary>
    public const string BindsRegion = "binds-a-region";

    /// <summary>The same binding when the secret is a string owned by the host.</summary>
    public const string BindsRegionFromText = "binds-a-region-from-text";

    public const string WritesNumber = "writes-a-number";

    public const string CarriesRoutine = "boundaryCarries";

    public const string StoredRoutine = "boundaryStored";

    public const string HoldsRoutine = "boundaryHolds";

    /// <summary>The operand of the boxing host call that gives which way a site passes the value.</summary>
    public const int Directs = 2;

    /// <summary>The number both sides read as no object. No host object is stored as it.</summary>
    public const long Nothing = 0;

    public const int Places = 64;

    /// <summary>
    /// The number of bits the host table uses to identify an object. Its ordinals are 32-bit integers.
    /// </summary>
    public const int TableBits = 31;

    /// <summary>The cost of one host call including placing its result where a caller reads it.</summary>
    public const int HostCallCost = 2;

    /// <summary>The cost of storing one value without a rotation.</summary>
    public const int StoreCost = 2;

    /// <summary>The extra cost of a rotation.</summary>
    public const int TurnCost = 3;

    public static MeaningType Word => WordMasks.Word;

    public static int MaxElements => HostArrayArgument.MaxElements;

    /// <summary>Gets the name of each service the host provides in the order a form above reads them.</summary>
    public static IReadOnlyList<string> Services { get; } = [.. Shaped().Select(service => service.Named)];

    /// <summary>Gets the services reached by host call number in numbering order.</summary>
    public static IReadOnlyList<string> Numbered { get; } =
    [
        MakesFault, FloatingArithmetic, InitialisesOnce, TestsType, BoxesValue, MakesArray, TextLength,
        TextOut, TextIn, BindsRegion, BindsRegionFromText
    ];

    /// <summary>Gets the shape of each service the host provides in service order.</summary>
    public static IReadOnlyList<CrossedShape> Served { get; } =
    [
        .. Shaped().Select(
            service => new CrossedShape(
                service.Named, service.ReturnsReference, service.Carries, service.Run))
    ];

    /// <summary>Gets the number of values taken by the widest service the host provides.</summary>
    public static int Widest { get; } = Shaped().Max(service => service.Carries.Count);

    /// <summary>Returns the service a host call number reaches or null for a thunk.</summary>
    public static string? ServiceAt(int index, BoundaryLayout boundary)
    {
        var numbers = Numbers(boundary);
        for (var at = 0; at < numbers.Count; at++)
            if (numbers[at] == index)
                return Numbered[at];

        if (index == HeapTakeAt(boundary)) return EngineHostCalls.HeapTake;

        return index == HostObjectCheckAt(boundary) ? EngineHostCalls.HostObjectQuery : null;
    }

    public static int HostObjectCheckAt(BoundaryLayout boundary)
    {
        return boundary.FirstExternal - 2;
    }

    public static int HeapTakeAt(BoundaryLayout boundary)
    {
        return boundary.FirstExternal - 1;
    }

    public static bool IsNumbered(string service)
    {
        if (string.Equals(ReadsBox, service, StringComparison.Ordinal)) return true;
        if (string.Equals(WritesNumber, service, StringComparison.Ordinal)) return true;
        if (string.Equals(OpensText, service, StringComparison.Ordinal)) return true;

        foreach (var named in Numbered)
            if (string.Equals(named, service, StringComparison.Ordinal))
                return true;

        return false;
    }

    /// <summary>Returns the service that the direction at a site selects or null.</summary>
    public static string? Directed(string hostCall, IReadOnlyList<MeaningValue> operands)
    {
        if (!string.Equals(BoxesValue, hostCall, StringComparison.Ordinal)) return null;
        if (operands.Count != GetHostObjectFlags(BoxesValue).Count) return null;

        return operands[Directs] is { Lifetime: LifetimeClass.Constant, Program: null } stated
               && stated.Bits == (long)BoxOp.Read
            ? ReadsBox
            : null;
    }

    /// <summary>Returns every host call of a build with the host's own services first.</summary>
    public static IReadOnlyList<CrossedShape> HostCall(RequirementSet set)
    {
        return [.. Served, .. set.Crossed];
    }

    /// <summary>Returns the position of a host call. Throws for a name this build does not contain.</summary>
    public static int PositionOf(string hostCall, RequirementSet set)
    {
        for (var at = 0; at < Services.Count; at++)
            if (string.Equals(Services[at], hostCall, StringComparison.Ordinal))
                return at;

        var member = set.PositionOf(hostCall);

        return member >= 0
            ? Services.Count + member
            : throw new EmissionException(
                $"No form calls '{hostCall}' because neither the host's own services nor the programs of this build "
                + "have a host call of that name.");
    }

    public static bool ReturnsHostObject(string service)
    {
        if (EngineHostCalls.Handles(service)) return false;

        foreach (var shape in Served)
            if (string.Equals(shape.Named, service, StringComparison.Ordinal))
                return shape.ReturnsHostObject;

        throw new EmissionException(
            $"The host provides no service named '{service}'. What it returns is undefined.");
    }

    /// <summary>Returns which values of a service are host objects. Throws for an undeclared name.</summary>
    public static IReadOnlyList<bool> GetHostObjectFlags(string service)
    {
        if (EngineHostCalls.Handles(service)) return [false];

        foreach (var shape in Served)
            if (string.Equals(shape.Named, service, StringComparison.Ordinal))
                return shape.ReferenceArguments;

        throw new EmissionException(
            $"The host provides no service named '{service}' and it is undefined which of its values are host "
            + "objects.");
    }

    /// <summary>Returns how many values of a run the callee of a service reads beyond the ones declared.</summary>
    public static int RunOf(string service)
    {
        if (EngineHostCalls.Handles(service)) return 0;

        foreach (var shape in Served)
            if (string.Equals(shape.Named, service, StringComparison.Ordinal))
                return shape.Run;

        throw new EmissionException(
            $"The host provides no service named '{service}'. What its callee reads past its own values is undefined.");
    }

    /// <summary>Returns a chosen run of selectors widened to cover every host call a build names.</summary>
    public static long Spanning(long chosen, RequirementSet set)
    {
        var hostCalls = Served.Count + set.Crossed.Count;
        var span = chosen;
        while (span < hostCalls) span <<= 1;

        return span;
    }

    public static CrossedShape ShapeAt(int at, RequirementSet set)
    {
        if (at >= 0 && at < Served.Count) return Served[at];

        var member = at - Served.Count;

        return member >= 0 && member < set.Crossed.Count
            ? set.Crossed[member]
            : throw new EmissionException(
                $"This build has {Served.Count + set.Crossed.Count} host calls and {at} is not one of them.");
    }

    public static string ServiceRoutine(int at)
    {
        return $"hostService{at}";
    }

    public static long PastEveryLocation(FormDescription description)
    {
        var store = FormCatalog.StoreOf(description, "a Boundary form");
        var held = description.Of(Requirement.Store).Parameters;
        var past = Math.Max(1L, store.Roles(held));
        foreach (var lifetime in StoredClasses.Every) past = Math.Max(past, store.Bound(lifetime, held));

        return past;
    }

    /// <summary>Returns the position past every value a requested Identity form uses to tag a location.</summary>
    public static long GetPositionPastTags(FormDescription description)
    {
        var past = PastEveryLocation(description);

        return description.Set.Needs(Requirement.Identity) ? Identities.Masked(Identities.FloorPlaces(past)) : past;
    }

    /// <summary>Declares the three routines of the family.</summary>
    public static IReadOnlyList<ApiMethod> Declared(IEngineTarget target)
    {
        return
        [
            target.DeclareRoutine(CarriesRoutine, Word, [Word]),
            target.DeclareRoutine(StoredRoutine, Word, [Word]),
            target.DeclareRoutine(HoldsRoutine, Word, [Word])
        ];
    }

    /// <summary>Declares one routine per host call that takes its values and returns one.</summary>
    public static IReadOnlyList<ApiMethod> DeclaredServices(IEngineTarget target, RequirementSet set)
    {
        List<ApiMethod> declared = [];
        var hostCalls = HostCall(set);
        for (var at = 0; at < hostCalls.Count; at++)
            declared.Add(
                target.DeclareRoutine(
                    ServiceRoutine(at), Word,
                    [.. Enumerable.Range(0, hostCalls[at].Words).Select(_ => Word)]));

        return declared;
    }

    /// <summary>Writes one host call and converts host object values in both directions.</summary>
    public static MeaningValue? WriteHostCall(
        IReadOnlyList<ApiMethod> converters,
        IReadOnlyList<ApiMethod> services,
        MeaningOp hostCall,
        CrossedWords held,
        IEngineTarget target,
        string form,
        RequirementSet set)
    {
        var at = PositionOf(
            hostCall.HostCall
            ?? throw new EmissionException(
                $"The Boundary form '{form}' writes a host call that the program does not name."),
            set);

        var shape = ShapeAt(at, set);
        if (held.GetMismatchReason(shape) is { } why)
            throw new EmissionException($"The host call '{shape.Named}' {why}.");

        var hostCalls = Served.Count + set.Crossed.Count;
        if (services.Count != hostCalls)
            throw new EmissionException(
                $"The Boundary form '{form}' calls {hostCalls} host calls and the engine API exposes "
                + $"{services.Count}.");

        List<MeaningValue> passed = [];
        for (var which = 0; which < hostCall.Operands.Count; which++)
            passed.Add(
                !held.HostObjectFlags[which]
                    ? hostCall.Operands[which]
                    : hostCall.LocatableArguments is { } told && which < told.Count && told[which]
                        ? WriteOutbound(converters, target, hostCall.Operands[which])
                        : target.Call(converters[HostValueRoutines.ToHost], [hostCall.Operands[which]])
                          ?? throw new EmissionException(
                              $"The Boundary form '{form}' reads the number from the callee and got none."));

        for (var which = passed.Count; which < shape.Words; which++)
            passed.Add(target.Constant(Word, Nothing));

        var returned = target.Call(services[at], passed)
                       ?? throw new EmissionException(
                           $"The host call '{shape.Named}' returns a value and the routine returned none.");

        if (!shape.ReturnsHostObject) return returned;

        return hostCall.LocatableResult
            ? Unfolded(converters, target, returned)
            : target.Call(converters[HostValueRoutines.FromHost], [returned])
              ?? throw new EmissionException(
                  $"The Boundary form '{form}' stores what the host returned and got none.");
    }

    public static void WriteHostEntry(
        ActivationAccess access,
        MeaningProgram entry,
        long named,
        int extent,
        IReadOnlyList<MeaningValue> received,
        IEngineTarget target,
        string form)
    {
        if (!entry.IsEntry)
            throw new EmissionException(
                $"The Boundary form '{form}' writes the host entry into program {entry.Id} but the host does not enter "
                + "that program.");

        if (received.Count != entry.Parameters.Count)
            throw new EmissionException(
                $"Program {entry.Id} receives {entry.Parameters.Count} values and the host passed "
                + $"{received.Count}.");

        if (extent < 1)
            throw new EmissionException(
                $"The Boundary form '{form}' places the activation of the entry over {extent} locations but an "
                + "activation has at least one.");

        target.Call(
            access.Records[ActivationRoutines.Enter],
            [target.Constant(Word, extent), target.Constant(Word, 0), target.Constant(Word, entry.AddressedPositions)]);

        for (var which = 0; which < received.Count; which++)
            access.WritePassInput(
                target, target.Constant(Word, named), target.Constant(Word, which), received[which]);

        target.Call(access.Records[ActivationRoutines.Begin], [target.Constant(Word, named)]);
    }

    /// <summary>Writes the value this engine uses for a number passed in by a caller outside it.</summary>
    public static MeaningValue Unfolded(IReadOnlyList<ApiMethod> converters, IEngineTarget target, MeaningValue number)
    {
        var carried = target.Call(converters[HostValueRoutines.FromHost], [number])
                      ?? throw new EmissionException(
                          "A host object is stored as an integer and the fold returned none.");
        var passed = WordMasks.Clear(target, number);

        return WordMasks.Either(
            target,
            WordMasks.Both(target, carried, passed),
            WordMasks.Both(target, WordMasks.Negated(target, number), WordMasks.Not(target, passed)));
    }

    /// <summary>Writes the number returned to an outside caller for a value that may belong to either side.</summary>
    public static MeaningValue WriteOutbound(
        IReadOnlyList<ApiMethod> converters, IEngineTarget target, MeaningValue word)
    {
        var number = target.Call(converters[HostValueRoutines.ToHost], [word])
                     ?? throw new EmissionException(
                         "A stored value is read back as a number and the read returned none.");
        var host = target.Call(converters[HostValueRoutines.IsHostObject], [word])
                   ?? throw new EmissionException(
                       "A stored value is distinguished from a location and the test returned none.");

        return WordMasks.Either(
            target,
            WordMasks.Both(target, number, host),
            WordMasks.Both(target, WordMasks.Negated(target, word), WordMasks.Not(target, host)));
    }

    /// <summary>Writes a value rotated within its low bits by a chosen amount.</summary>
    public static MeaningValue WriteRotateLeft(IEngineTarget target, MeaningValue value, long by, long bits)
    {
        AssertRotateLeft(by, bits);
        if (by == 0) return value;

        var up = WordMasks.Both(
            target,
            target.Compute(MeaningEffect.ShiftLeft, Word, [value, target.Constant(Word, by)]),
            target.Constant(Word, Masked(bits)));

        var down = target.Compute(
            MeaningEffect.ShiftRight, Word, [value, target.Constant(Word, bits - by)]);

        return WordMasks.Either(target, up, down);
    }

    /// <summary>Returns a value rotated within its low bits.</summary>
    public static ulong RotateLeft(ulong value, long by, long bits)
    {
        AssertRotateLeft(by, bits);
        if (by == 0) return value;

        return ((value << (int)by) | (value >> (int)(bits - by))) & (ulong)Masked(bits);
    }

    /// <summary>Returns a value rotated right within its low bits.</summary>
    public static ulong RotateRight(ulong value, long by, long bits)
    {
        return by == 0 ? value : RotateLeft(value, bits - by, bits);
    }

    public static long Masked(long places)
    {
        if (places >= 1 && places < Places) return (1L << (int)places) - 1;

        throw new ArgumentOutOfRangeException(
            nameof(places), places, "A run of bits is at least one bit and shorter than the whole value.");
    }

    private static void AssertRotateLeft(long by, long bits)
    {
        if (bits >= 2 && bits < Places && by >= 0 && by < bits) return;

        throw new ArgumentOutOfRangeException(
            nameof(by), by,
            $"A rotation of {by} bits within a run of {bits} bits is outside it. A run has at least two bits and fewer "
            + "than a whole value.");
    }

    private static IReadOnlyList<int> Numbers(BoundaryLayout boundary)
    {
        return
        [
            boundary.MakeException, boundary.FloatArithmetic, boundary.TypeInitializerOnce, boundary.TypeTest,
            boundary.BoxFramework, boundary.MakeArray, boundary.TextLength, boundary.TextOut, boundary.TextIn,
            boundary.BindSecret, boundary.BindSecretText
        ];
    }

    private static (string Named, bool ReturnsReference, IReadOnlyList<bool> Carries, int Run)[] Shaped()
    {
        return
        [
            (MakesFault, true, [false], 0),
            (FloatingArithmetic, false, [false, false, false], 0),
            (InitialisesOnce, false, [false, false], 0),
            (TestsType, false, [false, true], 0),
            (BoxesValue, true, [false, false, false], 0),
            (ReadsBox, false, [false, true, false], 0),
            (MakesArray, true, [false, false], MaxElements),
            (TextLength, false, [true], 0),
            (TextOut, true, [false, false], 0),
            (TextIn, false, [true, false, false], 0),
            (BindsRegion, false, [false, false], 0),
            (BindsRegionFromText, false, [true], 0),
            (WritesNumber, false, [false, false, false, false], 0),
            (OpensText, true, [false, false, false], 0)
        ];
    }
}
