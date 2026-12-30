using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Values;
using Echo.Ast;

namespace CyutieVM.Core.Select.Lowering;

// Folds the buffer csc builds for a params call taking a ReadOnlySpan{T} into one host call that builds an array.
internal sealed partial class BlockLowerer
{
    private bool TryLowerInlineArrayIdiom(InstructionExpression<CilInstruction> e, CilInstruction ins,
        out (EClassId Id, Width Width)? result)
    {
        result = null;
        if (_inlineBuffers.Count == 0) return false;

        if (InlineArrayIdiom.TryZero(e, out var zeroed) && Pending(zeroed) is { } zeroing)
        {
            zeroing.Claim();
            return true;
        }

        if (InlineArrayIdiom.TryElementStore(e, out var written, out var index, out var value)
            && Pending(written) is { } filling)
        {
            filling.Claim();
            if (!filling.TryRecord(index, Eval(value!).Id)) filling.Disqualify();
            return true;
        }

        if (InlineArrayIdiom.TrySpan(e, out var spanned, out _, out _) && Pending(spanned) is { } built)
        {
            built.Claim();
            result = (LowerSpan(ins, built), Width.Int64);
            return true;
        }

        return false;
    }

    private EClassId LowerSpan(CilInstruction ins, PendingHostArray buffer)
    {
        if (!buffer.IsSole)
            throw Unsupported(ins,
                "A params buffer is claimed only where nothing but its own stores and its span read it. This one is "
                + "read elsewhere or left an element unwritten.");

        var elements = buffer.Elements();
        if (elements.Length > HostArrayArgument.MaxElements)
            throw Unsupported(ins,
                $"A params buffer of {elements.Length} elements is wider than the {HostArrayArgument.MaxElements} "
                + "one host call carries.");

        if (!HostArrayArgument.IsPassedAsNumber(buffer.ElementType) && !_core.AreAllHandles(elements))
            throw Unsupported(ins,
                $"A params buffer of '{buffer.ElementType.FullName}' holds a reference this compile cannot prove the "
                + "host already has and the host builds the array from the arguments.");

        if (!MetadataFacts.TryHostTypeIndex(
                buffer.ElementType, _core.Externals, out var typeIndex, out var refusal))
            throw Unsupported(ins,
                refusal ?? $"'{buffer.ElementType.FullName}' is a shape the host boundary cannot name.");

        return _core.EmitHostArray(typeIndex, elements);
    }

    private PendingHostArray? Pending(CilLocalVariable? local)
    {
        return local is not null && _inlineBuffers.TryGetValue(local, out var buffer) ? buffer : null;
    }

    private void FindInlineBuffers()
    {
        var taken = InlineArrayIdiom.CountAddressesTaken(_block.Statements);

        foreach (var statement in _block.Statements)
        foreach (var node in statement.GetAllNodes())
        {
            if (node is not Expression<CilInstruction> expression) continue;
            if (!InlineArrayIdiom.TrySpan(expression, out var local, out var length, out var elementType))
                continue;

            if (_inlineBuffers.TryGetValue(local!, out var already))
            {
                already.Disqualify();
                continue;
            }

            var buffer = new PendingHostArray(elementType!, length);
            buffer.Bind(taken.GetValueOrDefault(local!));
            _inlineBuffers[local!] = buffer;
        }
    }
}
