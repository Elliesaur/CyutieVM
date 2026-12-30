using System.Globalization;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Scheduling;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Compile.ExceptionHandling;

/// <summary>Assigns one bit to every exception type a whole program can raise or catch.</summary>
internal sealed class ExceptionTypeTable
{
    private const string ExceptionTypeName = "System.Exception";

    private static readonly string[][] SynthesizedChains =
    [
        ["System.DivideByZeroException", "System.ArithmeticException", "System.SystemException", ExceptionTypeName],
        ["System.OverflowException", "System.ArithmeticException", "System.SystemException", ExceptionTypeName],
        ["System.NullReferenceException", "System.SystemException", ExceptionTypeName],
        ["System.IndexOutOfRangeException", "System.SystemException", ExceptionTypeName],
        ["System.InvalidCastException", "System.SystemException", ExceptionTypeName],
        ["System.OutOfMemoryException", "System.SystemException", ExceptionTypeName]
    ];

    private static readonly string[] ReservedNames =
    [
        "System.DivideByZeroException",
        "System.ArithmeticException",
        "System.SystemException",
        ExceptionTypeName,
        "System.OverflowException",
        "System.NullReferenceException",
        "System.IndexOutOfRangeException",
        "System.InvalidCastException",
        "System.OutOfMemoryException"
    ];

    private readonly Dictionary<string, long> _bits;
    private readonly IReadOnlyList<ExceptionChain> _chains;
    private readonly CompileReads? _reads;

    private ExceptionTypeTable(Dictionary<string, long> bits, IReadOnlyList<ExceptionChain> chains)
    {
        _bits = bits;
        _chains = chains;
    }

    private ExceptionTypeTable(ExceptionTypeTable read, CompileReads reads)
    {
        _bits = read._bits;
        _chains = read._chains;
        _reads = reads;
    }

    public static ExceptionTypeTable Build(IEnumerable<MethodDefinition> methods, ulong seed)
    {
        var chains = new Dictionary<string, ExceptionChain>(StringComparer.Ordinal);
        foreach (var synthesized in SynthesizedChains)
            chains[synthesized[0]] = new ExceptionChain(synthesized, false);

        var clauseNames = new SortedSet<string>(StringComparer.Ordinal);

        foreach (var method in methods)
        {
            if (method.CilMethodBody is not { } body) continue;

            // A clause's type needs a bit even if no compiled code raises it. A host method may throw it.
            foreach (var handler in body.ExceptionHandlers)
                if (handler.ExceptionType?.FullName is { } clause)
                    clauseNames.Add(clause);

            var instructions = body.Instructions;
            var filters = body.ExceptionHandlers.Any(handler => handler.HandlerType == CilExceptionHandlerType.Filter);
            for (var i = 0; i < instructions.Count; i++)
            {
                // A filter's exception type appears only in the type test inside its body.
                if (filters && instructions[i].OpCode.Code is CilCode.Isinst or CilCode.Castclass
                    && instructions[i].Operand is ITypeDefOrRef tested
                    && DerivesFromException(tested)
                    && tested.FullName is { } testedName)
                    clauseNames.Add(testedName);

                // An exception may be thrown far from where it is created. Such a throw reads its mask from the object.
                if (instructions[i].OpCode.Code != CilCode.Newobj) continue;
                if ((instructions[i].Operand as IMethodDescriptor)?.DeclaringType is not { } made) continue;
                if (!DerivesFromException(made)) continue;
                if (ChainOf(made) is not { } chain) continue;
                chains[chain.Names[0]] = chain;
            }
        }

        var names = new SortedSet<string>(clauseNames, StringComparer.Ordinal);
        foreach (var chain in chains.Values)
        foreach (var name in chain.Names)
            names.Add(name);

        // The synthesized faults must take the first ordinals in the order ExceptionMask expects. The guards that raise
        // them derive their masks from the seed alone.
        var bits = new Dictionary<string, long>(StringComparer.Ordinal);
        var ordinal = 0;
        foreach (var name in ReservedNames)
        {
            bits[name] = ExceptionMask.ForOrdinal(ordinal, seed);
            ordinal++;
        }

        foreach (var name in names)
        {
            if (bits.ContainsKey(name)) continue;
            if (ordinal >= ExceptionMask.Capacity) break;
            bits[name] = ExceptionMask.ForOrdinal(ordinal, seed);
            ordinal++;
        }

        return new ExceptionTypeTable(bits, [.. chains.Values]);
    }

    /// <summary>Maps the name hash of each known exception type to its bit.</summary>
    public IReadOnlyDictionary<long, long> HashedBits()
    {
        if (_reads is not null)
            return _reads.Read(static sources => sources.ExceptionTypes!.HashedBits(), Canonical.Of);

        var hashed = new Dictionary<long, long>(_bits.Count);
        foreach (var (name, bit) in _bits)
            hashed[ExceptionMask.NameHash(name)] = bit;
        return hashed;
    }

    public long RaiseMaskFor(ITypeDescriptor thrownType)
    {
        if (_reads is not null)
            return _reads.Read(sources => sources.ExceptionTypes!.RaiseMaskFor(thrownType), Written);

        var chain = ChainOf(thrownType)
                    ?? throw new NotSupportedException(
                        $"{thrownType.FullName} has no name to build a raise mask from.");

        var mask = ExceptionMask.None;
        foreach (var name in chain.Names)
        {
            if (!_bits.TryGetValue(name, out var bit))
                throw new NotSupportedException(
                    $"This program names more than {ExceptionMask.Capacity} exception types and {name} has no bit.");
            mask |= bit;
        }

        return mask;
    }

    public bool TryCatchMask(string? fullName, out long mask)
    {
        if (_reads is not null)
        {
            var result = _reads.Read(
                sources => sources.ExceptionTypes!.TryCatchMask(fullName, out var one) ? one : (long?)null,
                static one => one is { } found ? Written(found) : "none");
            mask = result ?? ExceptionMask.None;

            return result is not null;
        }

        mask = ExceptionMask.None;
        if (fullName is null) return false;

        foreach (var chain in _chains)
            if (chain.Truncated && !chain.Names.Contains(fullName, StringComparer.Ordinal))
                return false;

        return _bits.TryGetValue(fullName, out mask);
    }

    public static IReadOnlyList<string>? ChainNamesOf(ITypeDescriptor type)
    {
        if (ChainOf(type) is not { } chain) return null;

        List<string> names = [.. chain.Names];
        if (!string.Equals(names[^1], ExceptionTypeName, StringComparison.Ordinal)) names.Add(ExceptionTypeName);

        return names;
    }

    /// <summary>Determines whether a type provably derives from <c>System.Exception</c>.</summary>
    public static bool DerivesFromException(ITypeDescriptor type)
    {
        var seen = new HashSet<ITypeDefOrRef>(ReferenceEqualityComparer.Instance);
        var current = type.ToTypeDefOrRef();

        while (current is not null && seen.Add(current))
        {
            if (current.FullName is not { } name) return false;
            if (name == ExceptionTypeName) return true;

            current = BaseOf(current);
        }

        return false;
    }

    public bool TryRaiseMaskFor(ITypeDescriptor thrownType, out long mask)
    {
        if (_reads is not null)
        {
            var result = _reads.Read(
                sources => sources.ExceptionTypes!.TryRaiseMaskFor(thrownType, out var one) ? one : (long?)null,
                static one => one is { } found ? Written(found) : "none");
            mask = result ?? ExceptionMask.None;

            return result is not null;
        }

        mask = ExceptionMask.None;
        if (ChainOf(thrownType) is not { } chain) return false;

        foreach (var name in chain.Names)
        {
            if (!_bits.TryGetValue(name, out var bit)) return false;
            mask |= bit;
        }

        return true;
    }

    /// <summary>Creates a view of this table that records every query made of it.</summary>
    public ExceptionTypeTable Reading(CompileReads reads)
    {
        return new ExceptionTypeTable(this, reads);
    }

    private static string Written(long mask)
    {
        return mask.ToString(CultureInfo.InvariantCulture);
    }

    private static ExceptionChain? ChainOf(ITypeDescriptor type)
    {
        var names = new List<string>();
        var current = type.ToTypeDefOrRef();

        for (var depth = 0; current is not null && depth < 64; depth++)
        {
            if (current.FullName is not { } name) return null;
            names.Add(name);
            if (name == ExceptionTypeName) return new ExceptionChain(names, false);

            if (BaseOf(current) is { } next)
            {
                current = next;
                continue;
            }

            // Every exception derives from the base even when the steps between are unseen.
            names.Add(ExceptionTypeName);
            return new ExceptionChain(names, true);
        }

        return null;
    }

    private static ITypeDefOrRef? BaseOf(ITypeDefOrRef type)
    {
        return (type as TypeDefinition ?? type.ResolveDefinition())?.BaseType;
    }

    private readonly record struct ExceptionChain(IReadOnlyList<string> Names, bool Truncated);
}
