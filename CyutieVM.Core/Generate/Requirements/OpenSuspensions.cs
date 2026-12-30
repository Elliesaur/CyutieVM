using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Metadata;

namespace CyutieVM.Core.Generate.Requirements;

/// <summary>Proves how many suspensions an assembly can have open at once.</summary>
internal static class OpenSuspensions
{
    /// <summary>The largest bound that may be proven. Beyond it the number is treated as unbounded.</summary>
    public const int Most = 4096;

    private const string Start = "Start";

    /// <summary>
    ///     Returns the largest number of suspensions the assembly can have open. Zero means no bound is proven.
    /// </summary>
    public static int Bound(ModuleDefinition module)
    {
        if (module.ManagedEntryPointMethod is not { } entry) return 0;

        Dictionary<MethodDefinition, MethodReading> read = [];
        HashSet<MethodDefinition> escaping = [];
        foreach (var type in module.GetAllTypes())
        {
            if (ToolchainTypes.IsToolchainOwn(type)) continue;

            foreach (var method in type.Methods)
            {
                if (method.CilMethodBody is not { } body) continue;

                var reading = new MethodReading();
                read[method] = reading;
                foreach (var instruction in body.Instructions)
                    if (!Read(instruction, reading, escaping))
                        return 0;
            }
        }

        var reaching = Reaching(read);
        if (reaching.Count == 0) return 0;

        foreach (var method in reaching)
        {
            var reading = read[method];
            if (reading.Indirect || reading.Loops || escaping.Contains(method)) return 0;
            if (method.IsVirtual && !IsMachine(method.DeclaringType)) return 0;
        }

        var counts = Counted(read, reaching, entry);
        if (counts is null) return 0;

        long bound = 0;
        foreach (var method in reaching)
            if (read[method].Machines.Count > 0)
                bound += counts.GetValueOrDefault(method);

        return bound is >= 0 and <= Most ? (int)Math.Max(1, bound) : 0;
    }

    private static bool Read(CilInstruction instruction, MethodReading reading, HashSet<MethodDefinition> escaping)
    {
        switch (instruction.OpCode.Code)
        {
            case CilCode.Calli:
                reading.Indirect = true;

                return true;

            case CilCode.Ldftn or CilCode.Ldvirtftn:
                if (OwnDefinitions.FindMethod(instruction.Operand) is { } target)
                    escaping.Add(target);

                return true;

            case CilCode.Call or CilCode.Callvirt or CilCode.Newobj:
                return Called(instruction, reading);
        }

        foreach (var target in CilFlow.Targets(instruction))
            if (target <= instruction.Offset)
                reading.Loops = true;

        return true;
    }

    private static bool Called(CilInstruction instruction, MethodReading reading)
    {
        if (instruction.Operand is IMethodDescriptor { DeclaringType: { } declaring } called
            && AsyncBuilderMarshal.IsBuilder(declaring))
        {
            if (called.Name?.Value != Start) return true;

            if (called is not MethodSpecification { Signature: { } generic }
                || generic.TypeArguments.Count != 1
                || OwnDefinitions.FindType(generic.TypeArguments[0]) is not { } machine)
                return false;

            if (AsyncBuilderMarshal.ResumptionOf(machine) is not { } resumes) return false;

            reading.Machines.Add(resumes);

            return true;
        }

        if (OwnDefinitions.FindMethod(instruction.Operand) is { } target)
            reading.Calls.Add(target);

        return true;
    }

    private static HashSet<MethodDefinition> Reaching(Dictionary<MethodDefinition, MethodReading> read)
    {
        HashSet<MethodDefinition> reaching = [];
        foreach (var (method, reading) in read)
            if (reading.Machines.Count > 0)
                reaching.Add(method);

        bool grew;
        do
        {
            grew = false;
            foreach (var (method, reading) in read)
            {
                if (reaching.Contains(method)) continue;
                if (!reading.Calls.Concat(reading.Machines).Any(reaching.Contains)) continue;

                reaching.Add(method);
                grew = true;
            }
        }
        while (grew);

        return reaching;
    }

    private static Dictionary<MethodDefinition, long>? Counted(
        Dictionary<MethodDefinition, MethodReading> read, HashSet<MethodDefinition> reaching, MethodDefinition entry)
    {
        Dictionary<MethodDefinition, long> counts = [];
        foreach (var method in reaching)
            if (ReferenceEquals(method, entry) || method.IsConstructor && method.IsStatic)
                counts[method] = 1;

        Dictionary<MethodDefinition, int> waiting = [];
        foreach (var method in reaching) waiting[method] = 0;

        foreach (var method in reaching)
            foreach (var callee in Callees(read[method], reaching))
                waiting[callee]++;

        Queue<MethodDefinition> ready = new(reaching.Where(method => waiting[method] == 0));
        var settled = 0;
        while (ready.Count > 0)
        {
            var method = ready.Dequeue();
            settled++;
            var times = counts.GetValueOrDefault(method);
            foreach (var callee in Callees(read[method], reaching))
            {
                counts[callee] = counts.GetValueOrDefault(callee) + times;
                if (counts[callee] > Most) return null;

                if (--waiting[callee] == 0) ready.Enqueue(callee);
            }
        }

        return settled == reaching.Count ? counts : null;
    }

    private static IEnumerable<MethodDefinition> Callees(MethodReading reading, HashSet<MethodDefinition> reaching)
    {
        foreach (var callee in reading.Calls)
            if (reaching.Contains(callee))
                yield return callee;

        foreach (var machine in reading.Machines)
            if (reaching.Contains(machine))
                yield return machine;
    }

    private static bool IsMachine(TypeDefinition? type)
    {
        if (type is null) return false;

        var signature = type.ToTypeSignature();

        return AsyncBuilderMarshal.IsStateMachine(signature) || AsyncBuilderMarshal.IsStateMachineByValue(signature);
    }

    private sealed class MethodReading
    {
        public List<MethodDefinition> Calls { get; } = [];

        public List<MethodDefinition> Machines { get; } = [];

        public bool Loops { get; set; }

        public bool Indirect { get; set; }
    }
}
