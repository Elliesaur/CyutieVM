using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.ControlFlow;
using Xunit;

namespace CyutieVM.Tests;

public sealed class BlockReachabilityTests
{
    [Fact]
    public void AFinallyReachesWhatFollowsItsTry()
    {
        var cfg = CreateGuarded(CilExceptionHandlerType.Finally);

        var reached = BlockReachability.Backward(cfg, [Last(cfg)]);

        Assert.Contains(cfg.ExceptionHandlers[0].Handlers[0].HandlerEntry, reached);
    }

    [Fact]
    public void ATryReachesItsCatch()
    {
        var cfg = CreateGuarded(CilExceptionHandlerType.Exception);
        var region = cfg.ExceptionHandlers[0];

        var reached = BlockReachability.Backward(cfg, [region.Handlers[0].HandlerEntry]);

        Assert.Superset(region.ProtectedBlocks.ToHashSet(), reached);
        Assert.DoesNotContain(Last(cfg), reached);
    }

    [Theory]
    [InlineData(CilExceptionHandlerType.Finally)]
    [InlineData(CilExceptionHandlerType.Exception)]
    public void NothingReachesBackPastItsTry(CilExceptionHandlerType type)
    {
        var cfg = CreateGuarded(type);
        var first = cfg.Blocks.MinBy(block => block.Offset)!;

        Assert.Equal([first], BlockReachability.Backward(cfg, [first]));
    }

    private static Block Last(EchoCfg cfg)
    {
        return cfg.Blocks.MaxBy(block => block.Offset)!;
    }

    // A branch, a guarded call, its handler and a return.
    private static EchoCfg CreateGuarded(CilExceptionHandlerType type)
    {
        var module = new ModuleDefinition("Reachability");
        var method = new MethodDefinition(
            "Guarded", MethodAttributes.Public | MethodAttributes.Static,
            MethodSignature.CreateStatic(module.CorLibTypeFactory.Void));
        module.GetOrCreateModuleType().Methods.Add(method);
        var body = method.CilMethodBody = new CilMethodBody();
        var code = body.Instructions;

        var skip = code.Add(CilOpCodes.Br, new CilInstructionLabel());
        var start = code.Add(CilOpCodes.Nop);
        skip.Operand = start.CreateLabel();
        var leave = code.Add(CilOpCodes.Leave, new CilInstructionLabel());
        var isCatch = type == CilExceptionHandlerType.Exception;
        var handler = code.Add(isCatch ? CilOpCodes.Pop : CilOpCodes.Nop);
        var handled = isCatch
            ? code.Add(CilOpCodes.Leave, new CilInstructionLabel())
            : code.Add(CilOpCodes.Endfinally);
        var end = code.Add(CilOpCodes.Ret);
        leave.Operand = end.CreateLabel();
        if (isCatch) handled.Operand = end.CreateLabel();
        body.ExceptionHandlers.Add(new CilExceptionHandler
        {
            HandlerType = type,
            TryStart = start.CreateLabel(),
            TryEnd = handler.CreateLabel(),
            HandlerStart = handler.CreateLabel(),
            HandlerEnd = end.CreateLabel(),
            ExceptionType = isCatch ? module.CorLibTypeFactory.Object.Type : null
        });

        return EchoCfg.Build(method);
    }
}
