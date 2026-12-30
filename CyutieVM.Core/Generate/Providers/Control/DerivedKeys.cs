using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Masking;

namespace CyutieVM.Core.Generate.Providers.Control;

/// <summary>The keys by which the variant's slots refer to their redirections. There is one per slot.</summary>
internal sealed class DerivedKeys
{
    private const string KeyRun = "controlKeys";
    private const string OpensRoutine = "opensControlKeys";
    private static readonly MeaningType Word = Redirections.Word;

    private readonly ApiState? _values;
    private readonly ApiMethod? _replacement;

    private DerivedKeys(ApiState? held, ApiMethod? standIn)
    {
        _values = held;
        _replacement = standIn;
    }

    public static DerivedKeys FromRun(ApiState held)
    {
        return new DerivedKeys(held, null);
    }

    /// <summary>Uses a routine in place of the run. A check can then request any domain.</summary>
    public static DerivedKeys ForRoutine(ApiMethod derives)
    {
        return new DerivedKeys(null, derives);
    }

    /// <summary>Reads a slot's key the same way its reader does.</summary>
    public static DerivedKeys For(EngineBuild? build, EngineApi threaded, ApiMethod derives, ControlKeys keys)
    {
        if (keys.Keyed) return new DerivedKeys(null, null);

        return build is null ? ForRoutine(derives) : FromRun(threaded.StateFor(Redirections.KeyRun));
    }

    /// <summary>Returns what the variant threads. The first slot to ask declares it and the keys.</summary>
    public static EngineApi Joined(IEngineTarget target, EngineBuild? build, Func<EngineApi> position)
    {
        if (build is null) return position();

        EngineBuild open = build;

        return open.Threading(
            () => open.Target.Keys is null ? Threading(target, open, position()) : position());
    }

    /// <summary>Returns the domain and ordinal of each slot in run order.</summary>
    public static IReadOnlyList<(ulong Domain, int Ordinal)> GetDerivations(VariantAssignment variant, SlotRun run)
    {
        List<(ulong Domain, int Ordinal)> requested = [];
        for (var at = 0; at < run.Count; at++) requested.Add(ControlKeys.GetDerivation(variant, run.Absolute(at)));

        return requested;
    }

    /// <summary>Writes the key by which one slot refers to its redirections.</summary>
    public MeaningValue Of(IEngineTarget target, ControlKeys keys)
    {
        if (keys.Keyed) return keys.Read(target);

        if (_values is not null) return target.Read(_values, target.Constant(Word, keys.Index));

        return target.Call(
                   _replacement ?? throw new EmissionException("These derived keys have no reader."),
                   [
                       target.Constant(Word, unchecked((long)keys.Domain)),
                       target.Constant(Word, keys.Ordinal)
                   ])
               ?? throw new EmissionException("The derivation returns an integer and this call returned none.");
    }

    private static EngineApi Threading(IEngineTarget target, EngineBuild build, EngineApi position)
    {
        var keys = target.DeclareExtent(KeyRun, Word, build.Run.Count);
        var opens = target.DeclareRoutine(OpensRoutine, null, []);
        target.Begin(opens);
        Fill(target, MaskingSites.Derivation(build), keys, GetDerivations(build.Variant, build.Run));
        target.Return(null);
        target.End();

        return position.Holding(Redirections.KeyRun, keys).Exposing(Redirections.OpensKeys, opens);
    }

    private static void Fill(
        IEngineTarget target,
        ApiMethod derives,
        ApiState keys,
        IReadOnlyList<(ulong Domain, int Ordinal)> requested)
    {
        for (var at = 0; at < requested.Count; at++)
        {
            var derived = target.Call(
                              derives,
                              [
                                  target.Constant(Word, unchecked((long)requested[at].Domain)),
                                  target.Constant(Word, requested[at].Ordinal)
                              ])
                          ?? throw new EmissionException("The derivation returns an integer and this call returned none.");

            target.Write(keys, derived, target.Constant(Word, at));
        }
    }
}
