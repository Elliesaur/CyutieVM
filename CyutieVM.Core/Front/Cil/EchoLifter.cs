using AsmResolver.DotNet;
using CyutieVM.Core.Compile;
using CyutieVM.Core.Compile.Layout;
using CyutieVM.Core.Front.Generics;
using CyutieVM.Core.Front.Metadata;
using CyutieVM.Core.Front.Ssa;
using CyutieVM.Core.Front.Structs;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Select.Lowering;
using CyutieVM.Core.Vm;
using CallConventionSelector = CyutieVM.Core.Compile.Calls.CallConventionSelector;
using ConventionPlan = CyutieVM.Core.Compile.Calls.ConventionPlan;
using ConventionPlanner = CyutieVM.Core.Compile.Calls.ConventionPlanner;
using ExceptionTypeTable = CyutieVM.Core.Compile.ExceptionHandling.ExceptionTypeTable;
using ConstantPool = CyutieVM.Core.Compile.ConstantPool;
using ExternalResolver = CyutieVM.Core.Compile.Calls.ExternalResolver;
using StaticLayout = CyutieVM.Core.Compile.Layout.StaticLayout;
using TypeShape = CyutieVM.Core.Compile.Layout.TypeShape;

namespace CyutieVM.Core.Front.Cil;

/// <summary>Reads the methods, type layouts and generic clones of a module.</summary>
internal sealed class EchoLifter
{
    private readonly BoundaryLayout _boundary;
    private readonly bool _disableChecks;

    private readonly ITargetEngine _engine;

    private readonly ModuleDefinition _module;
    private readonly RegisterLayout _registers;
    private readonly ulong _seed;

    private readonly StaticLayout _statics;

    public EchoLifter(
        ModuleDefinition module,
        ulong seed,
        bool disableChecks,
        StaticLayout statics,
        BoundaryLayout boundary,
        RegisterLayout registers,
        ITargetEngine engine)
    {
        _module = module;
        _engine = engine;
        _seed = seed;
        _disableChecks = disableChecks;
        _statics = statics;
        _boundary = boundary;
        _registers = registers;
    }

    /// <summary>Reads every user type and bodied user method in a stable order.</summary>
    public ModuleLift LiftAll()
    {
        // One stable id per user type. The same shapes seed this read and the real lowering.
        var typeShapes = new Dictionary<int, TypeShape>();
        var objectShapes = new Dictionary<TypeDefinition, TypeShape>();
        var nextTypeId = 0;
        var hostMade = HostObjectsRewrite.InnerHostClasses(_module);
        foreach (var type in _module.GetAllTypes())
        {
            // A class that the level beneath makes on the host runs its own CLR members and has no cells.
            if (IsInfrastructureType(type) || hostMade.Contains(type)) continue;
            // Only the final method layout fixes dispatch slot indices. A placeholder is used here and the real lift
            // rebuilds every dispatch target. FromTypeDefinition would throw without a resolver.
            var shape = TypeShapeBuilder.FromTypeDefinition(type, nextTypeId++, ProbeDispatchIndex);
            typeShapes[shape.TypeId] = shape;
            objectShapes[type] = shape;
        }

        // Discovery must run before the probe because a method that names a specialized instantiation is probed against
        // its clones.
        var instantiations = GenericInstantiationClosure.Discover([.. BodiedMethods()]);

        // A family's shapes are registered before the probe and withdrawn together on failure because its members may
        // allocate each other.
        var specialized = SpecializedTypes.Build(
            instantiations, ref nextTypeId, ProbeDispatchIndex,
            family =>
            {
                foreach (var (clone, cloneShape) in family)
                {
                    typeShapes[cloneShape.TypeId] = cloneShape;
                    objectShapes[clone] = cloneShape;
                }

                var facts = ProbeFacts(family);
                if (family.All(member => member.Clone.Methods.All(method =>
                        method.CilMethodBody is null || CanLowerEveryBlock(method, typeShapes, objectShapes, facts))))
                    return true;

                foreach (var (clone, cloneShape) in family)
                {
                    typeShapes.Remove(cloneShape.TypeId);
                    objectShapes.Remove(clone);
                }

                return false;
            });

        var results = new List<MethodDefinition>(BodiedMethods());

        // The open definition's methods stay in the set. The fallback partition decides whether they are dead.
        foreach (var clone in specialized.Clones.Values)
        foreach (var method in clone.Methods)
            if (method.CilMethodBody is not null)
                results.Add(method);

        return new ModuleLift(results, typeShapes, objectShapes, instantiations, specialized);
    }

    private IEnumerable<MethodDefinition> BodiedMethods()
    {
        var helpers = ToolchainTypes.CalledHelpers(_module);
        foreach (var type in _module.GetAllTypes())
        foreach (var method in type.Methods)
            if (method.CilMethodBody is not null && (!IsInfrastructureType(type) || helpers.Contains(method)))
                yield return method;
    }

    // Builds the facts over a family's bodies in the same way the real compile does over all bodies.
    private (ConventionPlan Conventions, ExceptionTypeTable Exceptions) ProbeFacts(
        IReadOnlyList<(TypeDefinition Clone, TypeShape Shape)> family)
    {
        List<MethodDefinition> bodies =
            [.. family.SelectMany(member => member.Clone.Methods).Where(method => method.CilMethodBody is not null)];
        var index = new Dictionary<MethodDefinition, int>(ReferenceEqualityComparer.Instance);
        foreach (var method in bodies) index[method] = index.Count;

        var shapes = new Dictionary<TypeDefinition, TypeShape>(ReferenceEqualityComparer.Instance);
        foreach (var (clone, shape) in family) shapes[clone] = shape;

        return (ConventionPlanner.Plan(shapes, index, bodies, callee => callee),
            ExceptionTypeTable.Build(bodies, _seed));
    }

    private bool CanLowerEveryBlock(
        MethodDefinition method,
        IReadOnlyDictionary<int, TypeShape> typeShapes,
        IReadOnlyDictionary<TypeDefinition, TypeShape> objectShapes,
        (ConventionPlan Conventions, ExceptionTypeTable Exceptions) facts)
    {
        try
        {
            var cfg = EchoCfg.Build(method);
            var ssa = SsaBuilder.Build(cfg);

            // The probe must use the register file of the real compile to match it.
            var probeConvention = CallConventionSelector.For(
                0, _seed, CallConventionSelector.MaxArguments, _registers);
            var probeFrame = FrameLayoutPlanner.Plan(
                method, cfg, ssa, probeConvention, probeConvention, null);

            foreach (var block in cfg.Blocks)
                BlockLowerer.Lower(
                    block, ssa,
                    new CompileContext
                    {
                        Seed = _seed,
                        TypeShapes = typeShapes,
                        ObjectShapes = objectShapes,
                        Externals = new ExternalResolver(_boundary),
                        Boundary = _boundary,
                        Constants = new ConstantPool(),
                        Statics = _statics,

                        Registers = _registers,
                        Memory = _statics.Memory,
                        Engine = _engine,
                        Geometry = _engine.GeometryOf(_statics, probeConvention),
                        Elements = ElementLayout.CellEach,
                        DisableChecks = _disableChecks,
                        Method = method,
                        InternalCallee = ProbeIndex,
                        Conventions = facts.Conventions,
                        ExceptionTypes = facts.Exceptions,
                        ReturnBufferOffsets = probeFrame.ReturnBufferOffsets,
                        MemoryBackedSlotOffsets = probeFrame.MemoryBackedSlotOffsets
                    });

            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static int ProbeDispatchIndex(MethodDefinition _)
    {
        return 0;
    }

    // Calls to methods of a clone's family count as internal too. The clone has no module until the real compile.
    private int? ProbeIndex(IMethodDescriptor callee)
    {
        var definition = callee as MethodDefinition ?? OwnDefinitions.FindMethod(callee);

        return definition is { CilMethodBody: not null, DeclaringType: { } owner }
               && ReferenceEquals(GenericTypeSpecializer.ModuleOf(owner), _module)
            ? 0
            : null;
    }

    private static bool IsInfrastructureType(TypeDefinition type)
    {
        return ToolchainTypes.IsToolchainOwn(type);
    }
}
