using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using Xunit;

namespace CyutieVM.Tests;

public sealed class IrreducibleLoopSplitterTests
{
    [Fact]
    public void ALoopThatNothingEntersStaysAsItIs()
    {
        var module = new ModuleDefinition("Splitter");
        var method = new MethodDefinition(
            "Dead", MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void));
        module.GetOrCreateModuleType().Methods.Add(method);
        var body = method.CilMethodBody = new CilMethodBody();
        body.Instructions.Add(CilOpCodes.Ret);
        var start = body.Instructions.Add(CilOpCodes.Nop);
        body.Instructions.Add(CilOpCodes.Br, start.CreateLabel());

        IrreducibleLoopSplitter.Split(body);

        Assert.Equal(3, body.Instructions.Count);
    }
}
