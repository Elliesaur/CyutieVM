using System.Buffers.Binary;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Injection.Extensions;

namespace CyutieVM.Core.Compile.Shaping.Engine;

internal sealed class RuntimeMemberShuffler : IProtectionStage
{
    private const string Purpose = "runtime-members/v1";

    public string Name => "member shuffler";

    public IReadOnlyList<TypeDefinition> Run(IReadOnlyList<TypeDefinition> injected, RuntimeShaping shaping)
    {
        Shuffle(injected, shaping.Keys);
        return injected;
    }

    public static int Shuffle(IReadOnlyList<TypeDefinition> injected, KeySchedule keys)
    {
        var draw = new Random(BinaryPrimitives.ReadInt32LittleEndian(keys.Subkey(Purpose, 4)));
        var chosen = 0;

        foreach (var type in injected.SelfAndNested())
        {
            // The watermark's type contains only the mark and is left as written.
            if (Watermark.IsWatermarkType(type)) continue;

            if (Reorder(type.Methods, draw)) chosen++;
            if (HasFixedLayout(type)) continue;
            if (Reorder(type.Fields, draw)) chosen++;
        }

        return chosen;
    }

    private static bool HasFixedLayout(TypeDefinition type)
    {
        return type.IsEnum || type.IsSequentialLayout || type.IsExplicitLayout;
    }

    private static bool Reorder<T>(IList<T> members, Random draw)
        where T : class
    {
        if (members.Count < 2) return false;

        var order = members.ToArray();
        for (var i = order.Length - 1; i > 0; i--)
        {
            var j = draw.Next(i + 1);
            (order[i], order[j]) = (order[j], order[i]);
        }

        members.Clear();
        foreach (var member in order) members.Add(member);

        return true;
    }
}
