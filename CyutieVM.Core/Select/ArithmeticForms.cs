using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Select;

/// <summary>
///     Writes one arithmetic operation over the values on the stack in one of several equivalent sequences.
/// </summary>
internal static class ArithmeticForms
{
    internal static void Sum(FormChooser? draw, Action<CilInstruction> write)
    {
        switch (Form(draw, 3))
        {
            // Subtracting the negation of the second operand gives the sum.
            case 1:
                Negate(draw, write);
                write(new CilInstruction(CilOpCodes.Sub));
                break;

            // Subtracting the complement overshoots the sum by one.
            case 2:
                Complement(draw, write);
                write(new CilInstruction(CilOpCodes.Sub));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Sub));
                break;
            default:
                write(new CilInstruction(CilOpCodes.Add));
                break;
        }
    }

    internal static void Difference(FormChooser? draw, Action<CilInstruction> write)
    {
        switch (Form(draw, 3))
        {
            case 1:
                Negate(draw, write);
                write(new CilInstruction(CilOpCodes.Add));
                break;

            // The complement plus one is the negation.
            case 2:
                Complement(draw, write);
                write(new CilInstruction(CilOpCodes.Add));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Add));
                break;
            default:
                write(new CilInstruction(CilOpCodes.Sub));
                break;
        }
    }

    internal static void Product(FormChooser? draw, Action<CilInstruction> write)
    {
        if (Form(draw, 2) == 1)
        {
            Negate(draw, write);
            write(new CilInstruction(CilOpCodes.Mul));
            Negate(draw, write);

            return;
        }

        write(new CilInstruction(CilOpCodes.Mul));
    }

    internal static void ExclusiveOr(FormChooser? draw, Action<CilInstruction> write)
    {
        if (Form(draw, 2) == 1)
        {
            Complement(draw, write);
            write(new CilInstruction(CilOpCodes.Xor));
            Complement(draw, write);

            return;
        }

        write(new CilInstruction(CilOpCodes.Xor));
    }

    internal static void Negate(FormChooser? draw, Action<CilInstruction> write)
    {
        switch (Form(draw, 4))
        {
            case 1:
                write(new CilInstruction(CilOpCodes.Not));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Add));
                break;
            case 2:
                Push(write, -1L);
                write(new CilInstruction(CilOpCodes.Mul));
                break;
            case 3:
                Push(write, -1L);
                write(new CilInstruction(CilOpCodes.Xor));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Add));
                break;
            default:
                write(new CilInstruction(CilOpCodes.Neg));
                break;
        }
    }

    internal static void Complement(FormChooser? draw, Action<CilInstruction> write)
    {
        switch (Form(draw, 5))
        {
            case 1:
                Push(write, -1L);
                write(new CilInstruction(CilOpCodes.Xor));
                break;
            case 2:
                write(new CilInstruction(CilOpCodes.Neg));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Sub));
                break;
            case 3:
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Add));
                write(new CilInstruction(CilOpCodes.Neg));
                break;
            case 4:
                Push(write, -1L);
                write(new CilInstruction(CilOpCodes.Mul));
                Push(write, 1L);
                write(new CilInstruction(CilOpCodes.Sub));
                break;
            default:
                write(new CilInstruction(CilOpCodes.Not));
                break;
        }
    }

    private static int Form(FormChooser? draw, int forms)
    {
        return draw?.Of(forms) ?? 0;
    }

    private static void Push(Action<CilInstruction> write, long word)
    {
        write(new CilInstruction(CilOpCodes.Ldc_I8, word));
    }
}
