using AsmResolver.DotNet;
using AsmResolver.DotNet.Code.Cil;
using AsmResolver.PE.DotNet.Cil;
using CyutieVM.Core.Generate.Emit.Keys;
using CyutieVM.Core.Generate.Forms.Routines;
using CyutieVM.Core.Generate.Forms;
using CyutieVM.Core.Generate.Meaning;
using CyutieVM.Core.Generate.Providers.Readiness;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Emit.Host;

/// <summary>Describes what one callee reaches of the surrounding engine beyond the values it receives.</summary>
internal sealed class HostCalleeAccess
{
    private readonly IlTarget _target;
    private readonly EngineBuild _build;
    private readonly IReadOnlyDictionary<int, ITypeDefOrRef> _types;

    private HostTypes? _named;
    private HostValues? _values;
    private FieldDefinition? _claimed;
    private EngineSpinLock? _initialiser;
    private EngineSpinLock? _atomic;
    private bool _typesResolved;

    public HostCalleeAccess(
        IlTarget target, EngineBuild build, IReadOnlyDictionary<int, ITypeDefOrRef> types, int guarded, ulong seed)
    {
        _target = target;
        _build = build;
        _types = types;
        Seed = seed;
        Guarded = guarded >= 0
            ? guarded
            : throw new ArgumentOutOfRangeException(
                nameof(guarded), guarded, "A secret guards no fewer regions than none.");
    }

    /// <summary>Gets the number of parts a candidate gives a key to.</summary>
    public int Guarded { get; }

    /// <summary>Gets what the numbers of this emission are drawn from.</summary>
    public ulong Seed { get; }

    /// <summary>
    /// Writes a read of what one position of the program's own memory means and leaves the value on the stack.
    /// </summary>
    public void WritePositionMeaning(CilMethodBody body, CilLocalVariable position)
    {
        var il = body.Instructions;
        il.Add(CilOpCodes.Ldc_I8, Memory());
        il.Add(CilOpCodes.Ldloc, position);
        il.Add(CilOpCodes.Call, Reads());
    }

    /// <summary>Gets what drops the numbers this engine keeps. <c>null</c> means the engine keeps them.</summary>
    public KeptNumbers? Kept => _target.Kept;

    public HostHandles Handles => _target.Handles;

    /// <summary>Gets what returns the random value of the run or null if this engine has none.</summary>
    public IMethodDescriptor? DrawsRunValue => _target.Supplied(RunWord.Named);

    public HostTypes? Named()
    {
        if (_typesResolved) return _named;

        _typesResolved = true;
        _named = HostTypes.DeclaredIn(_target, _types);

        return _named;
    }

    public HostValues Values()
    {
        return _values ??= HostValues.DeclaredIn(_target, Handles);
    }

    /// <summary>Returns the run holding the guards whose initializer a caller has already claimed.</summary>
    public FieldDefinition Claimed()
    {
        if (_claimed is { } already) return already;

        var module = _target.Holder.DeclaringModule
            ?? throw new EmissionException("This target's holder belongs to no module.");

        _claimed = new FieldDefinition(
            _target.NextName(),
            EngineAccess.Field,
            module.DefaultImporter.ImportTypeSignature(typeof(HashSet<long>)));

        _target.Holder.Fields.Add(_claimed);

        return _claimed;
    }

    /// <summary>Returns the gate that stays acquired while a caller has claimed an initializer.</summary>
    public EngineSpinLock InitialiserGate()
    {
        if (_initialiser is { } declared) return declared;

        _initialiser = EngineSpinLock.Declare(_target);
        _target.WaitsParked(_initialiser, true);

        return _initialiser;
    }

    /// <summary>Returns the gate that guards each read or write of one value of the program's memory.</summary>
    public EngineSpinLock AtomicGate()
    {
        if (_atomic is { } declared) return declared;

        _atomic = EngineSpinLock.Declare(_target);
        _target.WaitsParked(_atomic);

        return _atomic;
    }

    /// <summary>
    ///     Gets whether every entry of this engine claims its own block. Two entries may then run at once.
    /// </summary>
    public bool Isolates => _target.Isolates;

    public MethodDefinition Reads()
    {
        return _target.Expose(Access()[StoreRoutines.Read]);
    }

    public MethodDefinition Puts()
    {
        return _target.Expose(Access()[StoreRoutines.Write]);
    }

    /// <summary>Returns the ordinal of the class the program's own memory lives in.</summary>
    public static long Memory()
    {
        return StoredClasses.Ordinal(LifetimeClass.Dynamic);
    }

    /// <summary>
    /// Returns the member that gives one part the key a candidate derives. <c>null</c> means no part is staged.
    /// </summary>
    public MethodDefinition? Binds()
    {
        if (!_build.Published(Requirement.Readiness)) return null;

        var family = _build.Api(Requirement.Readiness).EntriesFor(Stagings.StagesRegions);

        return family.Count == Stagings.Family.Count
            ? _target.Expose(family[ReadinessRoutines.Bind])
            : throw new EmissionException(
                $"A staging declares {Stagings.Family.Count} routines but this one declares {family.Count}.");
    }

    public int Stages()
    {
        if (!_build.Published(Requirement.Readiness)) return 0;

        var chosen = _build.Description.Of(Requirement.Readiness);

        return FormCatalog.ProviderOf(chosen) is IReadinessForm form
            ? form.Staged(chosen.Parameters)
            : throw new EmissionException(
                $"The Readiness form '{chosen.Form}' does not serve Readiness and stages nothing.");
    }

    public MethodDefinition Derives()
    {
        return _target.Expose(_build.Api(Requirement.Seed).EntryFor(Stagings.DerivesWords));
    }

    /// <summary>Returns the domain and position that the chosen Readiness form's own schedule is based on.</summary>
    public IReadOnlyList<long> Schedule()
    {
        if (!_build.Description.Set.Needs(Requirement.Readiness)) return [];

        var parameters = _build.Description.Of(Requirement.Readiness).Parameters;

        return [parameters.Number(Stagings.DerivationDomain), parameters.Number(Stagings.DerivationOrdinal)];
    }

    private IReadOnlyList<ApiMethod> Access()
    {
        var access = _build.Api(Requirement.Store).EntriesFor(StoredClasses.AddressableLocations);

        return access.Count == 2
            ? StoreSite.UseHosted(access, "engine reach")
            : throw new EmissionException(
                $"A location's access declares a read and a write but this one declares {access.Count}.");
    }
}
