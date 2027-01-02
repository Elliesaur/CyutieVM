using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Front.Generics;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>Writes the code that picks one of several copies while the program runs.</summary>
internal sealed class PathChooser
{
    /// <summary>The copies of a place that mostly stays with one.</summary>
    public const int SeldomCopies = 2;

    private const string Purpose = "paths/v1";

    private readonly ModuleDefinition _module;
    private readonly KeySchedule _keys;
    private readonly Random _draw;
    private TypeDefinition? _routine;

    public PathChooser(ModuleDefinition module, KeySchedule keys)
    {
        _module = module;
        _keys = keys;
        _draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey($"{Purpose}/bits", sizeof(int))));
    }

    /// <summary>Gets how many places pick a copy.</summary>
    public int Count { get; private set; }

    /// <summary>Gets the methods this added to the program.</summary>
    public IEnumerable<MethodDefinition> Added => _routine?.Methods ?? Enumerable.Empty<MethodDefinition>();

    private MethodDefinition Next => Routine.Methods.Single(method => method.Name == nameof(PathRoutine.Next));

    private TypeDefinition Routine => _routine ??= AddRoutine();

    /// <summary>Has every call of a place pick a copy.</summary>
    public PathPick PickEachTime(int copies)
    {
        Count++;

        return new PathPick(
            _module.CorLibTypeFactory.Int32,
            [CilInstruction.CreateLdcI4(copies), new CilInstruction(CilOpCodes.Call, Next)]);
    }

    /// <summary>Has a place mostly stay with one of two copies. This costs little where the code repeats.</summary>
    public PathPick PickSeldom()
    {
        Count++;
        var path = Routine.Fields.Single(field => field.Name == nameof(PathRoutine.Path));

        return new PathPick(_module.CorLibTypeFactory.Int32,
        [
            new CilInstruction(CilOpCodes.Ldsfld, path),
            new CilInstruction(CilOpCodes.Ldc_I4, 32 + _draw.Next(30)),
            new CilInstruction(CilOpCodes.Shr_Un),
            new CilInstruction(CilOpCodes.Conv_I4),
            new CilInstruction(CilOpCodes.Ldc_I4, SeldomCopies - 1),
            new CilInstruction(CilOpCodes.And)
        ]);
    }

    /// <summary>Has a program draw its first number before anything else.</summary>
    public void Start(MethodDefinition entry)
    {
        if (_routine is null) return;

        entry.CilMethodBody!.Instructions.InsertRange(0,
        [
            CilInstruction.CreateLdcI4(1), new CilInstruction(CilOpCodes.Call, Next), new CilInstruction(CilOpCodes.Pop)
        ]);
    }

    /// <summary>Has a method always take the first copy. Only the engine can draw a number.</summary>
    public void Settle(MethodDefinition method)
    {
        if (_routine is null || method.CilMethodBody is not { } body) return;

        foreach (var instruction in body.Instructions)
            if (ReferenceEquals(instruction.Operand, Next))
            {
                body.Instructions[body.Instructions.IndexOf(instruction) - 1].Become(CilOpCodes.Nop, null);
                instruction.Become(CilOpCodes.Ldc_I4_0, null);
            }
            else if (instruction.Operand is FieldDefinition { Name.Value: nameof(PathRoutine.Path) } field
                     && ReferenceEquals(field.DeclaringType, _routine))
            {
                instruction.Become(CilOpCodes.Ldc_I8, 0L);
            }
    }

    private TypeDefinition AddRoutine()
    {
        var routine = TemplateCloner.Clone(_module, [typeof(PathRoutine)])[0];

        // Every state comes up once before any repeats if the factor is one more than a multiple of four.
        var drawn = BinaryPrimitives.ReadInt64LittleEndian(_keys.Subkey(Purpose, sizeof(long)));
        var factor = routine.Methods.Single(method => method.Name == "Factor").CilMethodBody!.Instructions;
        factor.Clear();
        factor.Add(CilOpCodes.Ldc_I8, (drawn & ~7L) | 5L);
        factor.Add(CilOpCodes.Ret);

        return routine;
    }
}
