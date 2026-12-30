using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;
using AsmResolver.PE.DotNet.Metadata.Tables;
using CyutieVM.Core.Compile.Injection;
using Xunit;

namespace CyutieVM.Tests;

public sealed class HotBodyTests
{
    [Fact]
    public void CallAfterLoopIsNotHot()
    {
        var bodies = new Bodies();
        var inside = bodies.Leaf("Inside");
        var after = bodies.Leaf("After");

        // The blocks are the body, the test, the exit and then the jumps into the test. The jump back from the end
        // spans the exit.
        var loop = bodies.Method("Loop");
        var code = loop.CilMethodBody!.Instructions;
        var test = new CilInstruction(CilOpCodes.Ldarg_0);
        var body = new CilInstruction(CilOpCodes.Ldarg_0);
        var entering = new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test));
        var back = new CilInstruction(CilOpCodes.Br, new CilInstructionLabel(test));
        code.Add(CilOpCodes.Br, new CilInstructionLabel(entering));
        code.Add(body);
        code.Add(CilOpCodes.Call, inside);
        code.Add(CilOpCodes.Br, new CilInstructionLabel(back));
        code.Add(test);
        code.Add(CilOpCodes.Brtrue, new CilInstructionLabel(body));
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, after);
        code.Add(CilOpCodes.Ret);
        code.Add(entering);
        code.Add(back);

        var hot = HotBodies.Find(bodies.All);

        Assert.Contains(inside, hot);
        Assert.DoesNotContain(after, hot);
    }

    [Fact]
    public void RunOnceBodyIsNotHot()
    {
        var bodies = new Bodies();
        var shared = bodies.Leaf("Shared");
        var mine = bodies.Leaf("Mine");
        var once = bodies.Calling("Once", mine, shared);
        var turn = bodies.Calling("Turn", shared);

        var walk = bodies.Method("Walk");
        var code = walk.CilMethodBody!.Instructions;
        var top = new CilInstruction(CilOpCodes.Ldarg_0);
        code.Add(top);
        code.Add(CilOpCodes.Call, once);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Call, turn);
        code.Add(CilOpCodes.Ldarg_0);
        code.Add(CilOpCodes.Brtrue, new CilInstructionLabel(top));
        code.Add(CilOpCodes.Ret);

        Assert.Equal([shared, mine, once, turn], HotBodies.Find(bodies.All).OrderBy(Order(bodies)));
        Assert.Equal(
            [shared, turn],
            HotBodies.Find(bodies.All, new HashSet<MethodDefinition> { once }).OrderBy(Order(bodies)));
    }

    private static Func<MethodDefinition, int> Order(Bodies bodies)
    {
        return method => bodies.All.ToList().IndexOf(method);
    }

    private sealed class Bodies
    {
        private readonly ModuleDefinition _module;
        private readonly TypeDefinition _type;
        private readonly List<MethodDefinition> _all = [];

        public Bodies()
        {
            var host = ModuleDefinition.FromFile(typeof(HotBodyTests).Assembly.Location);
            _module = new ModuleDefinition("HotSample.dll", (AssemblyReference)host.CorLibTypeFactory.CorLibScope);
            _type = new TypeDefinition(
                "Sample", "Hot", TypeAttributes.Public | TypeAttributes.Abstract | TypeAttributes.Sealed,
                _module.CorLibTypeFactory.Object.Type);
            _module.TopLevelTypes.Add(_type);
        }

        public IReadOnlyList<MethodDefinition> All => _all;

        public MethodDefinition Method(string name)
        {
            var words = _module.CorLibTypeFactory;
            var method = new MethodDefinition(
                name, MethodAttributes.Public | MethodAttributes.Static,
                MethodSignature.CreateStatic(words.Void, [words.Boolean]))
            {
                CilMethodBody = new CilMethodBody()
            };
            _type.Methods.Add(method);
            _all.Add(method);

            return method;
        }

        public MethodDefinition Leaf(string name)
        {
            var method = Method(name);
            method.CilMethodBody!.Instructions.Add(CilOpCodes.Ret);

            return method;
        }

        public MethodDefinition Calling(string name, params MethodDefinition[] callees)
        {
            var method = Method(name);
            var code = method.CilMethodBody!.Instructions;
            foreach (var callee in callees)
            {
                code.Add(CilOpCodes.Ldarg_0);
                code.Add(CilOpCodes.Call, callee);
            }

            code.Add(CilOpCodes.Ret);

            return method;
        }
    }
}
