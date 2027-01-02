using System.Numerics;
using AsmResolver.DotNet;
using CyutieVM.Core.Crypto.Primitives;
using CyutieVM.Core.Generate.Emit.Faces;

namespace CyutieVM.Core.Generate.Emit;

// The routines that share a body with another one.
internal sealed partial class IlTarget
{
    /// <summary>The most routines one is compared with to find the most similar one.</summary>
    private const int MostCompared = 16;

    private readonly List<(ApiMethod Routine, long Number)> _sharing = [];

    /// <summary>Gets how many pairs of routines share a body.</summary>
    public int SharedBodies { get; private set; }

    public void ShareBody(ApiMethod routine, long number)
    {
        if (RunByClr) _sharing.Add((routine, number));
    }

    /// <summary>
    ///     Lays similar routines over each other in pairs. It has to follow every pass that keeps the place of an
    ///     instruction.
    /// </summary>
    public void ShareBodies(ulong seed)
    {
        List<(ApiMethod Routine, FacedBody Body)> left = [];
        foreach (var (routine, number) in _sharing)
            if (FacedBody.Read(Realises(routine), number) is { } body)
                left.Add((routine, body));

        var order = left.ToArray();
        new SeededRandom(SeededRandom.Hash(seed, nameof(ShareBodies))).Shuffle<(ApiMethod, FacedBody)>(order);
        left = [.. order];
        Dictionary<MethodDefinition, MethodDefinition> moved = new(ReferenceEqualityComparer.Instance);
        while (left.Count > 1)
        {
            var (_, kept) = left[^1];
            left.RemoveAt(left.Count - 1);
            var best = -1;
            var most = 0.0;
            for (var at = left.Count - 1; at >= Math.Max(0, left.Count - MostCompared); at--)
            {
                var other = left[at].Body;
                var alike = CountAlike(kept, other);
                if (alike <= most || kept.Number == other.Number) continue;
                if (!AreCalledAlike(kept.Method, other.Method)) continue;

                best = at;
                most = alike;
            }

            if (best < 0) continue;

            var (routine, shared) = left[best];
            left.RemoveAt(best);
            TwoFacedBody.Write(kept, shared, BitOperations.TrailingZeroCount(kept.Number ^ shared.Number));
            moved[shared.Method] = kept.Method;
            Withdraw(routine, shared.Method);
            SharedBodies++;
        }

        _sites.RemoveAll(site => moved.ContainsKey(site.Method));

        foreach (var method in Declared.SelectMany(type => type.Methods).Where(one => one.CilMethodBody is not null))
        foreach (var instruction in method.CilMethodBody!.Instructions)
            if (instruction.Operand is MethodDefinition called && moved.TryGetValue(called, out var into))
                instruction.Operand = into;
    }

    private void Withdraw(ApiMethod routine, MethodDefinition method)
    {
        method.DeclaringType!.Methods.Remove(method);
        _routines.Remove(routine);
        _order.Remove(routine);
        _methodNames.Remove(method);
    }

    private static double CountAlike(FacedBody first, FacedBody second)
    {
        var shared = first.Shapes.Sum(shape => Math.Min(shape.Value, second.Shapes.GetValueOrDefault(shape.Key)));

        return (double)shared / Math.Max(1, Math.Max(first.Shapes.Values.Sum(), second.Shapes.Values.Sum()));
    }

    private static bool AreCalledAlike(MethodDefinition first, MethodDefinition second)
    {
        return first.IsStatic && second.IsStatic
               && first.Signature!.ToString() == second.Signature!.ToString();
    }
}
