using AsmResolver.DotNet;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Front.Analysis;
using CyutieVM.Core.Values;

namespace CyutieVM.Core.Select.Lowering.Rules;

internal interface ILoweringContext
{
    LiftCore Core { get; }

    EClassId ReadValue(CilInstruction instruction);

    (EClassId Id, Width Width)? BindValue(CilInstruction instruction, EClassId value);

    Width WidthOf(CilInstruction instruction);

    bool IsDeadStore(CilInstruction instruction);

    int FieldOffsetOf(CilInstruction instruction);

    int StaticOffsetOf(CilInstruction instruction);

    bool IsOneCellArrayElement(CilInstruction instruction);

    bool IsEngineArray(EClassId value);

    /// <summary>
    ///     Returns the type of the array literal a store writes into an array. It is <c>null</c> unless nothing else
    ///     reaches the literal.
    /// </summary>
    SzArrayTypeSignature? HostedLiteralOf(CilInstruction store);

    /// <summary>Gets the element width in cells. Zero means it is not proven.</summary>
    int ArrayElementCells(CilInstruction instruction);

    bool TryFoldStatic(CilInstruction instruction, out Value constant);

    bool TryTypeIdOf(CilInstruction instruction, out int typeId, out string? refusal);

    /// <summary>Resolves every shaped type that a value satisfying the instruction's target can have.</summary>
    bool TryTypeIdsOf(
        CilInstruction instruction, out IReadOnlyList<int> typeIds, out string? refusal);

    bool TryFrameworkTypeIndexOf(CilInstruction instruction, out int typeIndex, out string? refusal);

    /// <summary>
    ///     Resolves the host's index for a framework type and the keys of every module type that satisfies it.
    /// </summary>
    bool TryMixedTypeTestOf(
        CilInstruction instruction, out int typeIndex, out IReadOnlyList<int> typeIds, out string? refusal);

    /// <summary>
    ///     Resolves the host index of a module class that a level beneath instantiates and the keys of the other types
    ///     satisfying it.
    /// </summary>
    bool TryHostTypeTestOf(CilInstruction instruction, out int typeIndex, out IReadOnlyList<int> typeIds);

    /// <summary>
    ///     Resolves the host index of a type test's framework target. Callers must first show that no type of the
    ///     program satisfying it reaches the test.
    /// </summary>
    bool TryHostTypeIndexOf(CilInstruction instruction, out int typeIndex)
    {
        typeIndex = 0;
        return false;
    }

    /// <summary>Resolves the host index for the underlying type of one of the program's enums.</summary>
    bool TryUnderlyingIndexOf(TypeDefinition enumeration, out int typeIndex)
    {
        typeIndex = 0;
        return false;
    }

    /// <summary>Returns what may reach an operand or null if the program is not analyzed.</summary>
    Reached? ReachOf(CilInstruction consumer, int depth)
    {
        return null;
    }

    /// <summary>Determines whether every object of the program that may reach a type test stores its type.</summary>
    bool IsKeyedTest(CilInstruction instruction)
    {
        return false;
    }

    /// <summary>
    ///     Determines whether a type test targets a delegate type the program makes or the base of all delegates.
    /// </summary>
    bool IsEngineDelegateTest(CilInstruction instruction)
    {
        return false;
    }

    /// <summary>Lowers a box or an unbox.any of a framework value the host keeps in a box.</summary>
    EClassId LowerHostValue(CilInstruction instruction, EClassId operand);

    bool LoadsOnlyHostObjects(CilInstruction instruction);

    /// <summary>Returns the element type of the array being read. It is null if the body does not state it.</summary>
    TypeSignature? ArrayElementTypeOf(CilInstruction instruction);

    /// <summary>Records the concrete type of a field load if every write to the field proves the same type.</summary>
    void NoteConcreteTypeOfLoad(CilInstruction instruction, EClassId loaded)
    {
    }

    bool HasObjectReceiver(CilInstruction instruction);

    bool IsInFlightException(EClassId value);

    /// <summary>
    ///     Returns the raisable exception bits that the type <paramref name="instruction" /> names accepts.
    /// </summary>
    bool TryExceptionMaskOf(CilInstruction instruction, out long mask);

    Exception Unsupported(CilInstruction? instruction, string reason);
}
