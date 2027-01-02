using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Generate.Emit.Memory;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

// A run too large to write whole is a table of pages and each page is written when first stored into. A reservation for
// unbounded recursion then costs only its table and the touched pages at every level.
internal sealed partial class IlTarget
{
    /// <summary>The number of locations a run must have to be kept in pages.</summary>
    internal const int PagedFrom = 1 << 22;

    /// <summary>The number of locations a run kept by a fresh block must have to be kept in pages.</summary>
    internal const int FreshPagedFrom = 1 << 15;

    private readonly HashSet<ApiState> _paged = [];
    private readonly Dictionary<(bool Writes, ElementType Element), MethodDefinition> _pagedAccess = [];
    private EngineSpinLock? _paging;

    public bool IsPaged(ApiState state)
    {
        return _paged.Contains(state);
    }

    /// <summary>Returns the member that reads or writes a location of a run kept in pages.</summary>
    public MethodDefinition PagedAccess(bool writes, MeaningType type)
    {
        var element = Signature(type);
        var key = (writes, element.ElementType);
        if (!_pagedAccess.TryGetValue(key, out var access))
            _pagedAccess[key] = access = WritePagedAccess(writes, element);

        return access;
    }

    private bool UsesPages(MeaningType type, int locations, bool shared, bool whole)
    {
        var from = !shared && !whole && UsesFreshBlocks() ? FreshPagedFrom : PagedFrom;
        if (locations < from) return false;

        return type is { Bits: 64, IsFloating: false, IsReference: false } || (shared && type.IsReference);
    }

    private bool UsesFreshBlocks()
    {
        return _isolation is { Claim: BlockClaim.Fresh } && !(_serving is { } by && Sharing.Contains(by));
    }

    private void SizePages(FieldDefinition field, TypeSignature element, int locations)
    {
        var code = Initialising().CilMethodBody!.Instructions;
        var at = code.Count - 1;
        code.Insert(at, new CilInstruction(CilOpCodes.Ldc_I4, (locations + ActivationBlocks.PageSize - 1) / ActivationBlocks.PageSize));
        code.Insert(at + 1, new CilInstruction(CilOpCodes.Newarr, element.MakeSzArrayType().ToTypeDefOrRef()));
        code.Insert(at + 2, new CilInstruction(CilOpCodes.Stsfld, field));
    }

    private MethodDefinition WritePagedAccess(bool writes, TypeSignature element)
    {
        var corlib = _module.CorLibTypeFactory;
        var pages = element.MakeSzArrayType().MakeSzArrayType();
        var member = new MethodDefinition(
            CreateName(),
            EngineAccess.Member,
            writes
                ? MethodSignature.CreateStatic(corlib.Void, [pages, corlib.IntPtr, element])
                : MethodSignature.CreateStatic(element, [pages, corlib.IntPtr]));

        member.Parameters.PullUpdatesFromMethodSignature();
        Holder.Methods.Add(member);
        member.ImplAttributes |= MethodImplAttributes.AggressiveInlining;

        var body = new CilMethodBody { InitializeLocals = true };
        member.CilMethodBody = body;
        var page = new CilLocalVariable(element.MakeSzArrayType());
        var blank = new CilLocalVariable(element);
        body.LocalVariables.Add(page);
        body.LocalVariables.Add(blank);

        var code = body.Instructions;
        var table = member.Parameters[0];
        var index = member.Parameters[1];
        var type = element.ToTypeDefOrRef();
        var have = new CilInstruction(CilOpCodes.Ldloc, page);

        void Pick()
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg, table));
            code.Add(new CilInstruction(CilOpCodes.Ldarg, index));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageShift));
            code.Add(new CilInstruction(CilOpCodes.Shr));
            code.Add(new CilInstruction(CilOpCodes.Ldelem_Ref));
        }

        void Within()
        {
            code.Add(new CilInstruction(CilOpCodes.Ldarg, index));
            code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageSize - 1));
            code.Add(new CilInstruction(CilOpCodes.And));
            if (element.ElementType is ElementType.U8 or ElementType.I8) code.AddRange(Scattering());
        }

        Pick();
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        if (!writes)
        {
            var absent = new CilInstruction(CilOpCodes.Ldloc, blank);
            code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
            code.Add(new CilInstruction(CilOpCodes.Brfalse, new CilInstructionLabel(absent)));
            code.Add(have);
            Within();
            code.Add(new CilInstruction(CilOpCodes.Ldelem, type));
            code.Add(new CilInstruction(CilOpCodes.Ret));
            code.Add(absent);
            code.Add(new CilInstruction(CilOpCodes.Ret));

            return member;
        }

        var gate = _paging ??= EngineSpinLock.Declare(this);
        var laid = new CilInstruction(CilOpCodes.Call, gate.Exits);
        var fresh = new CilLocalVariable(element.MakeSzArrayType());
        body.LocalVariables.Add(fresh);
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(have)));

        // The page must be allocated before the gate is taken. Allocation may wait for a collection that needs every
        // thread at a safe point and a thread blocked at the gate cannot reach one.
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageSize));
        code.Add(new CilInstruction(CilOpCodes.Newarr, type));
        code.Add(new CilInstruction(CilOpCodes.Stloc, fresh));
        code.Add(new CilInstruction(CilOpCodes.Call, gate.Enters));
        Pick();
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Brtrue, new CilInstructionLabel(laid)));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, fresh));
        code.Add(new CilInstruction(CilOpCodes.Stloc, page));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, table));
        code.Add(new CilInstruction(CilOpCodes.Ldarg, index));
        code.Add(new CilInstruction(CilOpCodes.Ldc_I4, ActivationBlocks.PageShift));
        code.Add(new CilInstruction(CilOpCodes.Shr));
        code.Add(new CilInstruction(CilOpCodes.Ldloc, page));
        code.Add(new CilInstruction(CilOpCodes.Stelem_Ref));
        code.Add(laid);
        code.Add(have);
        Within();
        code.Add(new CilInstruction(CilOpCodes.Ldarg, member.Parameters[2]));
        code.Add(new CilInstruction(CilOpCodes.Stelem, type));
        code.Add(new CilInstruction(CilOpCodes.Ret));

        return member;
    }
}
