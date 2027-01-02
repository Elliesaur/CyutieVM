using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Meaning;

namespace CyutieVM.Core.Generate.Forms;

/// <summary>Stages what a condition guards and makes each part usable before its first read.</summary>
internal interface IReadinessForm : IFormProvider
{
    int Staged(FormParameters parameters);

    /// <summary>Returns the order in which parts become usable. Each comes after the part with its key.</summary>
    IReadOnlyList<int> Order(FormParameters parameters);

    /// <summary>Returns the key one staged part is masked under when no candidate supplied one.</summary>
    ulong KeyOf(int part, SeedWords words, FormParameters parameters);

    /// <summary>Returns the key of each part of a route once a candidate has supplied keys.</summary>
    IReadOnlyList<ulong> KeysAlong(
        IReadOnlyList<int> route, IReadOnlyList<ulong> bound, SeedWords words, FormParameters parameters);

    /// <summary>
    ///     Returns the key of a part from its own one and the part opened right before it. Nothing was opened before
    ///     the first.
    /// </summary>
    ulong KeyBehind(ulong key, IReadOnlyList<byte> opened, int before, FormParameters parameters)
    {
        return key;
    }

    /// <summary>Returns a part's usable bytes masked under a key as the artifact stores them.</summary>
    IReadOnlyList<byte> Stage(IReadOnlyList<byte> usable, ulong key);

    /// <summary>Returns the usable bytes of a part that an artifact stores masked under a key.</summary>
    IReadOnlyList<byte> Unstage(IReadOnlyList<byte> carried, ulong key);

    /// <summary>Writes what one operation requires of a staged part.</summary>
    MeaningValue WriteReady(
        IReadOnlyList<ApiMethod> stages, MeaningOp ready, IEngineTarget target, FormParameters parameters);
}
