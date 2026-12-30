using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Host;
using Xunit;

namespace CyutieVM.Tests;

public sealed class SystemBranchesTests
{
    [Theory]
    [InlineData(nameof(Chosen), true, 1)]
    [InlineData(nameof(Chosen), false, 2)]
    [InlineData(nameof(Refused), true, 3)]
    [InlineData(nameof(Refused), false, 4)]
    [InlineData(nameof(Guarded), true, 5)]
    [InlineData(nameof(Guarded), false, 6)]
    public void OnlyTheSideOfTheSystemIsLeft(string name, bool isWindows, int kept)
    {
        var body = Settled(name, isWindows);

        Assert.DoesNotContain(body.Instructions, instruction => instruction.OpCode.FlowControl is CilFlowControl.Call
            && instruction.ToString().Contains(nameof(OperatingSystem)));
        Assert.Equal([kept], body.Instructions.Where(IsNumber).Select(instruction => instruction.GetLdcI4Constant()));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void AnswerThatIsKeptBecomesANumber(bool isWindows, int kept)
    {
        var body = Settled(nameof(Kept), isWindows);

        Assert.Equal([kept], body.Instructions.Where(IsNumber).Select(instruction => instruction.GetLdcI4Constant()));
    }

    private static AsmResolver.DotNet.Code.Cil.CilMethodBody Settled(string name, bool isWindows)
    {
        var module = ModuleDefinition.FromFile(typeof(SystemBranchesTests).Assembly.Location);
        var type = module.TopLevelTypes.Single(one => one.Name == nameof(SystemBranchesTests));
        SystemBranches.Settle([type], isWindows);
        var body = type.Methods.Single(method => method.Name == name).CilMethodBody!;

        body.ComputeMaxStack();
        body.VerifyLabels();

        return body;
    }

    private static bool IsNumber(CilInstruction instruction)
    {
        return instruction.IsLdcI4();
    }

    private static int Chosen()
    {
        return OperatingSystem.IsWindows() ? 1 : 2;
    }

    private static int Refused(string text)
    {
        if (!OperatingSystem.IsWindows()) return text.Length + 4;

        return text.Length + 3;
    }

    private static int Guarded(string text)
    {
        if (OperatingSystem.IsWindows())
            try
            {
                return int.Parse(text) + 5;
            }
            catch (FormatException)
            {
                return text.Length;
            }

        return text.Length + 6;
    }

    private static bool Kept()
    {
        var isWindows = OperatingSystem.IsWindows();
        Console.WriteLine(isWindows);

        return isWindows;
    }
}
