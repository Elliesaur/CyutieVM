using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Boundary;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Describes which programs a running host reaches and which host calls those programs name.</summary>
internal sealed class HostPrograms
{
    /// <summary>The text a refusal of a program the host reaches adds after the program's position.</summary>
    public const string HostNote = " (reached by the host)";

    private readonly HashSet<int> _programs;
    private readonly HashSet<string> _hostCalls;

    private HostPrograms(HashSet<int> programs, HashSet<string> hostCalls)
    {
        _programs = programs;
        _hostCalls = hostCalls;
    }

    public static HostPrograms Nothing { get; } = new([], new HashSet<string>(StringComparer.Ordinal));

    public int Programs => _programs.Count;

    public static HostPrograms Of(IReadOnlyList<MeaningProgram> programs, IReadOnlySet<int> reached)
    {
        HashSet<int> stated = [];
        HashSet<string> hostCalls = new(StringComparer.Ordinal);
        foreach (var program in programs)
        {
            if (!reached.Contains(program.Id)) continue;

            stated.Add(program.Id);
            foreach (var operation in program.Operations)
            {
                // A suspension names the host call it reports through. A program that reaches one also reaches that
                // callee.
                if (operation.Effect is not (MeaningEffect.Cross or MeaningEffect.Suspend)
                    || operation.HostCall is not { } named)
                    continue;

                hostCalls.Add(Boundaries.Directed(named, operation.Operands) ?? named);
            }
        }

        return new HostPrograms(stated, hostCalls);
    }

    public bool Reaches(int program)
    {
        return _programs.Contains(program);
    }

    /// <summary>Returns whether a program the host reaches names one host call.</summary>
    public bool HasHostCall(string hostCall)
    {
        return _hostCalls.Contains(hostCall);
    }

    /// <summary>Names one program for a refusal message and says whether anything runs it.</summary>
    public string OfProgram(int program)
    {
        return Reaches(program)
            ? $"program {program}{HostNote}"
            : $"program {program} that the host neither enters nor reaches by an invocation this compile named";
    }

    /// <summary>Returns the message for a refusal of one host call and says whether anything takes it.</summary>
    public string OfHostCall(string hostCall)
    {
        return HasHostCall(hostCall)
            ? "A program the host reaches names this host call."
            : "No program the host reaches names this host call.";
    }
}
