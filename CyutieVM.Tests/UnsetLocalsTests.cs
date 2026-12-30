using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Structs;
using Xunit;

namespace CyutieVM.Tests;

public sealed class UnsetLocalsTests
{
    private static readonly TypeSignature Struct = new ModuleDefinition("Locals").CorLibTypeFactory.Int64;

    [Fact]
    public void ALocalSetFirstIsNotReachedAsZeros()
    {
        var (body, local) = CreateBody();
        Set(body, local);
        Read(body, local);
        body.Instructions.Add(CilOpCodes.Ret);

        Assert.False(new UnsetLocals(body).Contains(local));
    }

    [Fact]
    public void ALocalReadFirstIsReachedAsZeros()
    {
        var (body, local) = CreateBody();
        Read(body, local);
        Set(body, local);
        body.Instructions.Add(CilOpCodes.Ret);

        Assert.True(new UnsetLocals(body).Contains(local));
    }

    [Fact]
    public void ABranchPastTheSetReachesTheLocalAsZeros()
    {
        var (body, local) = CreateBody();
        var code = body.Instructions;
        code.Add(CilOpCodes.Ldc_I4_0);
        var branch = code.Add(CilOpCodes.Brtrue, new CilInstructionLabel());
        Set(body, local);
        branch.Operand = Read(body, local).CreateLabel();
        code.Add(CilOpCodes.Ret);

        Assert.True(new UnsetLocals(body).Contains(local));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AHandlerReachesWhatWasSetBeforeItsRegionAlone(bool isSetInside)
    {
        var (body, local) = CreateBody();
        var code = body.Instructions;
        if (!isSetInside) Set(body, local);
        var start = code.Add(CilOpCodes.Nop);
        if (isSetInside) Set(body, local);
        var leave = code.Add(CilOpCodes.Leave, new CilInstructionLabel());
        var handler = Read(body, local);
        code.Add(CilOpCodes.Endfinally);
        var end = code.Add(CilOpCodes.Ret);
        leave.Operand = end.CreateLabel();
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = CilExceptionHandlerType.Finally,
            TryStart = start.CreateLabel(),
            TryEnd = handler.CreateLabel(),
            HandlerStart = handler.CreateLabel(),
            HandlerEnd = end.CreateLabel()
        });

        Assert.Equal(isSetInside, new UnsetLocals(body).Contains(local));
    }

    private static (CilMethodBody Body, CilLocalVariable Local) CreateBody()
    {
        var body = new CilMethodBody();
        var local = new CilLocalVariable(Struct);
        body.LocalVariables.Add(local);

        return (body, local);
    }

    private static void Set(CilMethodBody body, CilLocalVariable local)
    {
        body.Instructions.Add(CilOpCodes.Ldloca, local);
        body.Instructions.Add(CilOpCodes.Initobj, Struct.ToTypeDefOrRef());
        body.Instructions.CalculateOffsets();
    }

    private static CilInstruction Read(CilMethodBody body, CilLocalVariable local)
    {
        var first = body.Instructions.Add(CilOpCodes.Ldloca, local);
        body.Instructions.Add(CilOpCodes.Pop);
        body.Instructions.CalculateOffsets();

        return first;
    }
}
