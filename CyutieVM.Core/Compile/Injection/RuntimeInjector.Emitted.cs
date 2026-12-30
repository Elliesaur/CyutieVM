using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Generate.Emit;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Protection.Model;

namespace CyutieVM.Core.Compile.Injection;

// An artifact that runs an emitted engine contains no copy of the written runtime. The one written member it keeps
// reads the process.
internal static partial class RuntimeInjector
{
    private static InjectedRuntime EmitRuntime(
        ModuleDefinition target,
        KeySchedule keys,
        RuntimeNeeds needs,
        InjectedNameStyle style,
        ProtectionPlan plan,
        EngineEmission emission)
    {
        var shaping = new EmittedEngineShaping(
            keys, style, plan, EngineHardening.Of(needs), !needs.FeedsNextLevel);
        var engine = new EngineEmitter(new FormCatalog(FormCatalog.Providers)).Emit(
            emission,
            keys,
            needs.Instrumentation,
            shaping);

        DropCompilerReference(target);

        return new InjectedRuntime
        {
            Engine = engine,
            Binding = engine.Bound,
            EngineBound = engine.Bound is not null,
            RefuseInstrumentation = engine.Refuses,
            Rewrites = shaping.Statements
        };
    }
}
