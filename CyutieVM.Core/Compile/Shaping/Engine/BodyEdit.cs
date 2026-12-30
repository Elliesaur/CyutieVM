using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Front.Cil.Extensions;
using CyutieVM.Core.Generate.Emit.Analysis;

namespace CyutieVM.Core.Compile.Shaping.Engine;

/// <summary>Opens one body for a change that is checked afterwards and restores it if the check fails.</summary>
internal sealed class BodyEdit
{
    private readonly MethodDefinition _method;
    private readonly CilInstruction[] _instructions;
    private readonly (CilOpCode OpCode, object? Operand)[] _forms;
    private readonly int _locals;
    private readonly CilLocalVariable?[] _temps = new CilLocalVariable?[4];
    private Dictionary<int, int>? _byOffset;

    private BodyEdit(MethodDefinition method, CilMethodBody body, StackReading reading)
    {
        _method = method;
        Body = body;
        Reading = reading;
        _instructions = [.. body.Instructions];
        _forms = [.. body.Instructions.Select(instruction => (instruction.OpCode, instruction.Operand))];
        _locals = body.LocalVariables.Count;
    }

    public CilMethodBody Body { get; }

    /// <summary>Gets the stack contents before each instruction as they were when the edit opened.</summary>
    public StackReading Reading { get; }

    public static BodyEdit? Open(MethodDefinition method)
    {
        if (method.CilMethodBody is not { } body || body.Instructions.Count == 0) return null;
        if (method.DeclaringModule is null) return null;

        body.Instructions.ExpandMacros();
        var reading = EmissionVerifier.Read(method);
        if (reading is not null) return new BodyEdit(method, body, reading);

        body.Instructions.OptimizeMacros();

        return null;
    }

    /// <summary>Returns a scratch local of the body whose value is not needed between two statements.</summary>
    public CilLocalVariable Temp(StackWidth width, int which)
    {
        if (which is not (0 or 1)) throw new ArgumentOutOfRangeException(nameof(which), which, "An edit holds two temporaries a width.");
        if (width is StackWidth.Other) throw new ArgumentException("A temporary holds a whole number.", nameof(width));

        var slot = (width is StackWidth.Wide ? 2 : 0) + which;
        if (_temps[slot] is { } held) return held;

        var module = _method.DeclaringModule
                     ?? throw new InvalidOperationException("This edit's method belongs to no module.");

        var local = Body.Declare(new CilLocalVariable(
            width is StackWidth.Wide ? module.CorLibTypeFactory.Int64 : module.CorLibTypeFactory.Int32));

        _temps[slot] = local;

        return local;
    }

    /// <summary>Declares a local of the body that nothing else reads or writes.</summary>
    public CilLocalVariable Fresh(StackWidth width)
    {
        if (width is StackWidth.Other) throw new ArgumentException("A temporary holds a whole number.", nameof(width));

        var module = _method.DeclaringModule
                     ?? throw new InvalidOperationException("This edit's method belongs to no module.");

        return Body.Declare(new CilLocalVariable(
            width is StackWidth.Wide ? module.CorLibTypeFactory.Int64 : module.CorLibTypeFactory.Int32));
    }

    public int? IndexOf(ICilLabel label)
    {
        if (_byOffset is null)
        {
            _byOffset = new Dictionary<int, int>();
            for (var at = 0; at < _instructions.Length; at++) _byOffset[_instructions[at].Offset] = at;
        }

        return _byOffset.TryGetValue(label.Offset, out var found) ? found : null;
    }

    /// <summary>Returns the positions that the branches of the body as opened jump to.</summary>
    public HashSet<int> Targets()
    {
        HashSet<int> targets = [];
        foreach (var instruction in _instructions)
        foreach (var label in instruction.Labels())
            if (IndexOf(label) is { } at)
                targets.Add(at);

        return targets;
    }

    public bool Replace(IReadOnlyList<CilInstruction> instructions)
    {
        var code = Body.Instructions;
        code.Clear();
        code.AddRange(instructions);

        if (EmissionVerifier.Read(_method) is not null)
        {
            code.OptimizeMacros();

            return true;
        }

        Restore();

        return false;
    }

    public void Close()
    {
        Body.Instructions.OptimizeMacros();
    }

    private void Restore()
    {
        var code = Body.Instructions;
        code.Clear();
        for (var at = 0; at < _instructions.Length; at++)
        {
            _instructions[at].OpCode = _forms[at].OpCode;
            _instructions[at].Operand = _forms[at].Operand;
            code.Add(_instructions[at]);
        }

        while (Body.LocalVariables.Count > _locals) Body.LocalVariables.RemoveAt(Body.LocalVariables.Count - 1);

        code.OptimizeMacros();
    }
}
