using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Emit;

/// <summary>Describes a routine an API exposes.</summary>
internal sealed class ApiMethod
{
    public ApiMethod(string name, bool callsHost, MeaningType? result, IReadOnlyList<MeaningType> parameters)
    {
        if (name.Length == 0) throw new ArgumentException("An entry declares its name.", nameof(name));

        foreach (var parameter in parameters)
            if (parameter is null)
                throw new ArgumentException("A parameter of this entry declares no type.", nameof(parameters));

        Name = name;
        CallsHost = callsHost;
        Result = result;
        Parameters = parameters;
    }

    public string Name { get; }

    /// <summary>Gets whether calling this routine leaves the engine for the host.</summary>
    public bool CallsHost { get; }

    public MeaningType? Result { get; }

    public IReadOnlyList<MeaningType> Parameters { get; }

    public void AssertAccepts(IReadOnlyList<MeaningValue> arguments)
    {
        if (arguments.Count != Parameters.Count)
            throw new EmissionException(
                $"{this} receives {Parameters.Count} values and this call declares {arguments.Count}.");

        for (var at = 0; at < arguments.Count; at++)
        {
            if (arguments[at] is null)
                throw new ArgumentException($"The value at position {at} is null.", nameof(arguments));

            if (!Parameters[at].Accepts(arguments[at].Type))
                throw new EmissionException(
                    $"{this} receives another type than the value given at position {at}.");
        }
    }

    public void AssertReturns(MeaningValue? value)
    {
        if (Result is null)
        {
            if (value is null) return;

            throw new EmissionException($"{this} returns nothing and this result declares a value.");
        }

        if (value is null)
            throw new EmissionException($"{this} returns a value and this result declares none.");

        if (!Result.Accepts(value.Type))
            throw new EmissionException($"{this} returns another type than this result declares.");
    }

    public override string ToString()
    {
        return CallsHost ? $"the host call '{Name}'" : $"the routine '{Name}'";
    }
}
