using System.Globalization;
using System.Runtime.ExceptionServices;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Select.Instructions;

namespace CyutieVM.Core.Compile;

internal sealed partial class Compiler
{
    private CallConvention EntryConvention(CallConvention real, MethodDefinition method)
    {
        // The registers come from the layout because a chosen file can reserve one inside the numeric range.
        var arity = method.Parameters.Count;
        var arguments = new ValueLocation[real.Arguments.Count];
        for (var i = 0; i < arguments.Length; i++)
            arguments[i] = i < arity && i < _options.Registers.EntryArgumentCapacity
                ? ValueLocation.Reg(_options.Registers.EntryArgument(i))
                : real.Arguments[i];

        return new CallConvention
        {
            MethodId = real.MethodId,
            FrameSize = real.FrameSize,
            SpillBaseOffset = real.SpillBaseOffset,
            SpillSlotCount = real.SpillSlotCount,
            SavedRaOffset = real.SavedRaOffset,
            SavedFpOffset = real.SavedFpOffset,
            Arguments = arguments,
            ReturnValue = real.ReturnValue,
            CalleeSaved = []
        };
    }

    private ProgramLayout? CompileProgramCore(
        int methodCount,
        int entryIndex,
        string entryName,
        IReadOnlyDictionary<int, int>? conventionOverrides,
        Func<int, CallConvention, bool, Func<int, int>, MethodRun, GeneratedCode> generateMethod,
        Func<int, string> named,
        IReadOnlySet<int>? emptyBodyIndices = null,
        Func<int, int>? argumentSlotsOf = null,
        IReadOnlySet<int>? additionalEntryIndices = null,
        List<CilInstruction>? inlinedSites = null,
        IReadOnlySet<int>? probed = null,
        PassSources? sources = null,
        Func<int, MethodDefinition?>? methodOf = null)
    {
        // A discarded attempt's flag-adjacency record must not survive into the committed compile's.
        FlagAdjacency = [];

        // Virtual overrides share one convention id to let callers marshal the same way for all of them.
        int ConventionIdOf(int methodIndex)
        {
            return conventionOverrides is not null && conventionOverrides.TryGetValue(methodIndex, out var id)
                ? id
                : methodIndex;
        }

        // The machine zeroes the entry's frame. Every method that shares an entry's convention is unbound from the path
        // value. This has to be recorded before generation.
        _entryConventionIds.Clear();
        _entryConventionIds.Add(ConventionIdOf(entryIndex));
        if (additionalEntryIndices is not null)
            foreach (var additional in additionalEntryIndices)
                _entryConventionIds.Add(ConventionIdOf(additional));

        // Methods that share a convention take the largest slot count. A missing slot would give a wrong address.
        var slotsByConvention = new Dictionary<int, int>();
        if (argumentSlotsOf is not null)
            for (var i = 0; i < methodCount; i++)
            {
                var conventionId = ConventionIdOf(i);
                var slots = Math.Max(argumentSlotsOf(i), CallConventionSelector.MaxArguments);
                slotsByConvention[conventionId] = slotsByConvention.TryGetValue(conventionId, out var seen)
                    ? Math.Max(seen, slots)
                    : slots;
            }

        int GetConventionSlots(int conventionId)
        {
            return slotsByConvention.TryGetValue(conventionId, out var slots)
                ? slots
                : CallConventionSelector.MaxArguments;
        }

        // A caller and its callee have to read the same table.
        _argumentSlotsOfConvention = GetConventionSlots;

        if (sources is not null)
        {
            var entries = new HashSet<int>(_entryConventionIds);
            var keys = _options.Keys;
            sources.ConventionIdOf = ConventionIdOf;
            sources.ArgumentSlotsOf = GetConventionSlots;
            sources.PathValueOf = PathValueOf is null ? null : id => PathValue(keys, entries, id);
        }

        CallConvention ConventionFor(int methodIndex)
        {
            var conventionId = ConventionIdOf(methodIndex);
            return CallConventionSelector.For(conventionId, _options.Seed,
                GetConventionSlots(conventionId), _options.Registers);
        }

        // Recursion makes total stack depth unbounded and every call checks it at run time. This only checks that a
        // single frame fits.
        for (var i = 0; i < methodCount; i++)
        {
            var frameSize = ConventionFor(i).FrameSize;
            if (frameSize >= ObjectLayout.FrameLimit(_statics.Memory, _options.Registers))
                throw new InvalidOperationException(
                    $"Method {i}'s frame size {frameSize} does not fit below the frame ceiling at {ObjectLayout.FrameLimit(_statics.Memory, _options.Registers)}; " +
                    "the region below it is reserved for call frames and must hold at least one.");
        }

        var order = new List<int> { entryIndex };
        for (var i = 0; i < methodCount; i++)
            if (i != entryIndex)
                order.Add(i);

        var generated = new GeneratedCode?[methodCount];
        var baseAddress = new int[methodCount];
        var methodConventions = new CallConvention[methodCount];
        foreach (var methodIndex in order) methodConventions[methodIndex] = ConventionFor(methodIndex);

        // An entry takes its arguments in registers, has no prologue and halts at the end. Trampolines count as
        // entries.
        bool IsEntry(int methodIndex)
        {
            return methodIndex == entryIndex || additionalEntryIndices?.Contains(methodIndex) == true;
        }

        // A callee inlined at every site is emitted with no code. It keeps its index and convention to stay
        // recognisable as an internal callee.
        List<int> compiled =
        [
            .. order.Where(methodIndex => emptyBodyIndices?.Contains(methodIndex) != true
                                          && probed?.Contains(methodIndex) != false)
        ];

        // A probe numbers types in a copy to keep them out of the build's numbering.
        var numberings = probed is null
            ? Numberings()
            : new CompileNumberings(
                Constants, Externals, _engine.Numbering is { } kinds ? IdentityRegister.Over(kinds.Types.Copy()) : null);

        // The identity used to reuse a compile from an earlier pass when its reads still match.
        string Identity(int methodIndex)
        {
            return string.Join(
                "\n",
                methodIndex.ToString(CultureInfo.InvariantCulture),
                IsEntry(methodIndex) ? "entry" : "called",
                Canonical.OfCached(methodConventions[methodIndex]),
                sources!.NameOf(methodOf!(methodIndex)));
        }

        Dictionary<int, (MethodRun Run, GeneratedCode Code)> recalled = [];
        var remembers = sources is not null && _memory is not null && methodOf is not null;
        if (remembers)
            foreach (var methodIndex in compiled)
                if (_memory!.Recall(methodOf!(methodIndex), Identity(methodIndex), sources!) is { } earlier)
                    recalled[methodIndex] = earlier;

        List<MethodFallbackSignal> refused = [];
        new MethodScheduler(Threads, _forecast).Run(
            compiled,
            numberings,
            named,
            (methodIndex, run) => generateMethod(
                methodIndex, methodConventions[methodIndex], IsEntry(methodIndex), ConventionIdOf, run),
            (methodIndex, run, code, raised) =>
            {
                if (raised is MethodFallbackSignal signal)
                {
                    refused.Add(signal);

                    return true;
                }

                if (raised is not null)
                {
                    if (refused.Count > 0) return false;

                    ExceptionDispatchInfo.Capture(raised).Throw();
                }

                generated[methodIndex] = code;
                Meaning.Absorb(run.Tally);
                inlinedSites?.AddRange(run.InlinedSites);

                if (remembers && methodOf!(methodIndex) is { } method)
                {
                    if (CompileMemory.CheckEnabled && recalled.TryGetValue(methodIndex, out var earlier))
                        Compare(method, earlier, run, code!);

                    _memory!.Remember(method, Identity(methodIndex), sources!, run, code!);
                }

                return true;
            },
            CompileMemory.CheckEnabled ? null : recalled,
            sources);

        if (refused.Count > 0) throw new PassRefusals(refused);

        if (probed is not null) return null;

        var cursor = 0;
        foreach (var methodIndex in order)
        {
            var code = generated[methodIndex] ?? new GeneratedCode { Code = [], Fixups = [] };
            RecordFlagAdjacency(methodIndex, code);

            generated[methodIndex] = code;
            baseAddress[methodIndex] = cursor;
            cursor += code.Code.Length;
        }

        return new ProgramLayout(
            ProgramLinker.Link(order, [.. generated.Select(code => code!)], baseAddress, cursor, entryName),
            baseAddress,
            methodConventions);
    }

    private static void Compare(
        MethodDefinition method, (MethodRun Run, GeneratedCode Code) earlier, MethodRun run, GeneratedCode code)
    {
        if (earlier.Run.Numberings.GetResults() != run.Numberings.GetResults()) return;

        if (Canonical.Of(earlier.Code) == Canonical.Of(code)
            && Canonical.Of(earlier.Run.Tally.Programs) == Canonical.Of(run.Tally.Programs))
            return;

        throw new InvalidOperationException(
            $"'{method.FullName}' compiled again reads every recorded value and writes another program. Something its "
            + "compile reads is not recorded.");
    }
}
