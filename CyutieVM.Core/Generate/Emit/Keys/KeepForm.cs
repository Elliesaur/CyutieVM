using System.Buffers.Binary;
using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Represents one way of keeping the number of a reading once it is read. It is kept under an address of the run
///     and means nothing in another run.
/// </summary>
internal sealed class KeepForm
{
    public const int DrawnBytes = 2 * sizeof(ulong) + HashForm.DrawnBytes;

    private const int Anchors = 3;

    private const int Tests = 3;

    private const int Joins = 3;

    private readonly int _anchor;
    private readonly int _test;
    private readonly int _join;
    private readonly bool _takesValue;
    private readonly bool _placesFirst;
    private readonly bool _storesFirst;
    private readonly long _mask;
    private readonly long _start;
    private readonly HashForm _spreads;

    /// <summary>Initializes one of the <see cref="Count" /> forms.</summary>
    public KeepForm(int index, ReadOnlySpan<byte> drawn)
    {
        _anchor = Take(ref index, Anchors);
        _test = Take(ref index, Tests);
        _join = Take(ref index, Joins);
        _takesValue = Take(ref index, 2) != 0;
        _placesFirst = Take(ref index, 2) != 0;
        _storesFirst = Take(ref index, 2) != 0;
        _mask = BinaryPrimitives.ReadInt64LittleEndian(drawn);
        _start = BinaryPrimitives.ReadInt64LittleEndian(drawn[8..]);
        _spreads = new HashForm(index, drawn[16..]);
    }

    public static int Count => Anchors * Tests * Joins * 2 * 2 * 2 * HashForm.Count;

    /// <summary>Surrounds a reading with the instructions that keep its number.</summary>
    public (List<CilInstruction> Instructions, HeldNumber Number) Write(
        BodyEdit edit, FieldDefinition known, CilLocalVariable number, IReadOnlyList<CilInstruction> read,
        UseLimit? uses = null, HeldNumber? under = null, FieldDefinition? blank = null)
    {
        var place = edit.Fresh(StackWidth.Wide);
        var kept = blank is null
            ? new CilInstruction(CilOpCodes.Ldloc, number)
            : new CilInstruction(CilOpCodes.Nop);
        CilInstruction[] loads =
            [new CilInstruction(CilOpCodes.Ldsfld, known), new CilInstruction(CilOpCodes.Stloc, number)];
        var places = Place(edit, known, place, under);
        List<CilInstruction> il =
        [
            .. _placesFirst ? places : [.. loads],
            .. _placesFirst ? loads : [.. places],
            new CilInstruction(CilOpCodes.Ldloc, number),
            .. GoWhereKept(kept),
            .. read,
            new CilInstruction(CilOpCodes.Ldloc, number)
        ];
        Hide(il, place);
        il.AddRange(uses is null && _storesFirst
            ?
            [
                new CilInstruction(CilOpCodes.Dup),
                new CilInstruction(CilOpCodes.Stsfld, known),
                new CilInstruction(CilOpCodes.Stloc, number)
            ]
            :
            [
                new CilInstruction(CilOpCodes.Stloc, number),
                .. uses is null ? [] : GoUntilOften(uses, kept),
                new CilInstruction(CilOpCodes.Ldloc, number),
                new CilInstruction(CilOpCodes.Stsfld, known)
            ]);
        il.Add(kept);
        if (blank is not null) return (il, new HeldNumber(number, this, place, blank));

        Show(il, place);
        il.Add(new CilInstruction(CilOpCodes.Stloc, number));

        return (il, new HeldNumber(number));
    }

    /// <summary>
    ///     Lists the instructions that hide a number while a routine does not need it. The blank field must stay zero.
    /// </summary>
    public (List<CilInstruction> Instructions, HeldNumber Number) Cover(
        BodyEdit edit, FieldDefinition known, CilLocalVariable number, FieldDefinition blank)
    {
        var place = edit.Fresh(StackWidth.Wide);
        var held = new HeldNumber(number, this, place, blank);

        return ([.. Place(edit, known, place), new CilInstruction(CilOpCodes.Ldloc, number), .. held.Store()], held);
    }

    /// <summary>Adds the instructions that hide the number on the stack.</summary>
    public void Hide(List<CilInstruction> il, CilLocalVariable place)
    {
        Apply(il, new CilInstruction(CilOpCodes.Ldc_I8, _mask), _join is 1 ? CilOpCodes.Add : CilOpCodes.Xor);
        Apply(il, new CilInstruction(CilOpCodes.Ldloc, place), _join switch
        {
            0 => CilOpCodes.Add,
            1 => CilOpCodes.Xor,
            _ => CilOpCodes.Sub
        });
    }

    /// <summary>Adds the instructions that turn the hidden number on the stack back.</summary>
    public void Show(List<CilInstruction> il, CilLocalVariable place)
    {
        Apply(il, new CilInstruction(CilOpCodes.Ldloc, place), _join switch
        {
            0 => CilOpCodes.Sub,
            1 => CilOpCodes.Xor,
            _ => CilOpCodes.Add
        });
        Apply(il, new CilInstruction(CilOpCodes.Ldc_I8, _mask), _join is 1 ? CilOpCodes.Sub : CilOpCodes.Xor);
    }

    private static int Take(ref int index, int choices)
    {
        var taken = index % choices;
        index /= choices;

        return taken;
    }

    private List<CilInstruction> Place(
        BodyEdit edit, FieldDefinition known, CilLocalVariable place, HeldNumber? under = null)
    {
        var importer = known.DeclaringModule!.DefaultImporter;
        List<CilInstruction> places =
        [
            new CilInstruction(CilOpCodes.Ldc_I8, _start),
            new CilInstruction(CilOpCodes.Stloc, place),
            .. Address(edit, known),
            new CilInstruction(CilOpCodes.Conv_U8)
        ];
        _spreads.Write(places, place, importer);
        if (under is null) return places;

        places.AddRange(under.Load());
        _spreads.Write(places, place, importer);

        return places;
    }

    // Only the handle of a type is taken. The collector moves static fields of an assembly that can be unloaded and the
    // runtime allocates each time for the handle of a method or a field.
    private IEnumerable<CilInstruction> Address(BodyEdit edit, FieldDefinition known)
    {
        var importer = known.DeclaringModule!.DefaultImporter;
        var type = _anchor switch
        {
            0 => known.DeclaringType!,
            1 => importer.ImportType(typeof(Exception)),
            _ => importer.ImportType(typeof(Attribute))
        };
        if (!_takesValue)
            return
            [
                new CilInstruction(CilOpCodes.Ldtoken, type),
                new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                    typeof(RuntimeTypeHandle).GetMethod(
                        nameof(RuntimeTypeHandle.ToIntPtr), [typeof(RuntimeTypeHandle)])!))
            ];

        var handle = edit.Body.Declare(new CilLocalVariable(importer.ImportTypeSignature(typeof(RuntimeTypeHandle))));

        return
        [
            new CilInstruction(CilOpCodes.Ldtoken, type),
            new CilInstruction(CilOpCodes.Stloc, handle),
            new CilInstruction(CilOpCodes.Ldloca, handle),
            new CilInstruction(CilOpCodes.Call, importer.ImportMethod(
                typeof(RuntimeTypeHandle).GetProperty(nameof(RuntimeTypeHandle.Value))!.GetMethod!))
        ];
    }

    private IEnumerable<CilInstruction> GoWhereKept(CilInstruction kept)
    {
        var label = new CilInstructionLabel(kept);

        return _test switch
        {
            0 => [new CilInstruction(CilOpCodes.Brtrue, label)],
            1 => [new CilInstruction(CilOpCodes.Ldc_I8, 0L), new CilInstruction(CilOpCodes.Bne_Un, label)],
            _ =>
            [
                new CilInstruction(CilOpCodes.Ldc_I8, 0L),
                new CilInstruction(CilOpCodes.Ceq),
                new CilInstruction(CilOpCodes.Brfalse, label)
            ]
        };
    }

    private static IEnumerable<CilInstruction> GoUntilOften(UseLimit uses, CilInstruction kept)
    {
        return
        [
            new CilInstruction(CilOpCodes.Ldsfld, uses.Count),
            new CilInstruction(CilOpCodes.Ldc_I8, 1L),
            new CilInstruction(CilOpCodes.Add),
            new CilInstruction(CilOpCodes.Dup),
            new CilInstruction(CilOpCodes.Stsfld, uses.Count),
            new CilInstruction(CilOpCodes.Ldc_I8, uses.Most),
            new CilInstruction(CilOpCodes.Ble, new CilInstructionLabel(kept))
        ];
    }

    private static void Apply(List<CilInstruction> il, CilInstruction operand, CilOpCode operation)
    {
        il.Add(operand);
        il.Add(new CilInstruction(operation));
    }
}
