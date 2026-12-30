using System.Buffers.Binary;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Crypto.Watermark;
using CyutieVM.Core.EGraph;
using CyutieVM.Core.Protection.Encoding;
using CyutieVM.Core.Select.Lowering;

namespace CyutieVM.Core.Compile;

internal sealed partial class Compiler
{
    private Func<int, long>? PathValueOf =>
        _options.Extraction == ExtractionPolicy.Hardening && !_options.DisableOptimization
            ? PathValueForMethod
            : null;

    private Func<SiteId, PathMutation>? PathMutationOf =>
        _options.Extraction == ExtractionPolicy.Hardening && !_options.DisableOptimization
            ? site => PathMutation.FromSite(_options.Keys, site)
            : null;

    private static IReadOnlySet<EClassId> AimedComparisons(
        BlockCode code, IReadOnlySet<CilInstruction> tainted)
    {
        HashSet<EClassId> aimed = [];
        foreach (var (id, origin) in code.Provenance)
            if (tainted.Contains(origin))
                aimed.Add(id);

        return aimed;
    }

    private long PathValueForMethod(int conventionId)
    {
        return PathValue(_options.Keys, _entryConventionIds, conventionId);
    }

    private static long PathValue(KeySchedule keys, IReadOnlySet<int> entered, int conventionId)
    {
        if (entered.Contains(conventionId)) return 0;

        return BinaryPrimitives.ReadInt64LittleEndian(keys.PathKey(new SiteId(conventionId, 0)));
    }
}
