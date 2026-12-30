using AsmResolver.DotNet;
using CyutieVM.Core.Compile.Shaping.Engine;
using CyutieVM.Core.Front.Cil;
using CyutieVM.Core.Front.Reflection;
using CyutieVM.Core.Front.Text;

namespace CyutieVM.Core.Front.Rewriting;

/// <summary>The module being rewritten, the build's options and the state rewrites pass on.</summary>
internal sealed class RewriteContext
{
    private IReadOnlyDictionary<MethodDefinition, IMethodDefOrRef>? _delegateWrappers;
    private HostObjectTypes? _heldTypes;
    private StringRuns? _strings;

    public RewriteContext(
        ModuleDefinition module, CompileOptions options, bool isLibrary, IReadOnlySet<MethodDefinition> unselected)
    {
        Module = module;
        Options = options;
        IsLibrary = isLibrary;
        Unselected = unselected;
        Names = new ProgramNames(options.Keys, options.NameStyle);
        Shims = new HostShims(module);
    }

    public ModuleDefinition Module { get; }

    public CompileOptions Options { get; }

    public bool IsLibrary { get; }

    /// <summary>Gets the unselected CLR methods.</summary>
    public IReadOnlySet<MethodDefinition> Unselected { get; }

    public ProgramNames Names { get; }

    /// <summary>Gets the methods added for the host to run and why.</summary>
    public HostShims Shims { get; }

    /// <summary>Gets the instance wrappers in front of static delegate targets. Throws before they are made.</summary>
    public IReadOnlyDictionary<MethodDefinition, IMethodDefOrRef> DelegateWrappers
    {
        get => _delegateWrappers ?? throw Unwritten(nameof(DelegateWrappers));
        set => _delegateWrappers = Once(_delegateWrappers, value, nameof(DelegateWrappers));
    }

    /// <summary>Gets the classes whose objects the host holds. Throws before they are read.</summary>
    public HostObjectTypes HeldTypes
    {
        get => _heldTypes ?? throw Unwritten(nameof(HeldTypes));
        set => _heldTypes = Once(_heldTypes, value, nameof(HeldTypes));
    }

    public StringRuns Strings
    {
        get => _strings ?? StringRuns.Unchanged;
        set => _strings = Once(_strings, value, nameof(Strings));
    }

    /// <summary>Returns the methods whose calls go to CLR code.</summary>
    public IReadOnlySet<MethodDefinition> Crossing()
    {
        return new HashSet<MethodDefinition>(
            Options.NativeMethods.Concat(Shims.Added.Keys).Concat(Options.MethodDepths.Keys).Concat(Unselected),
            ReferenceEqualityComparer.Instance);
    }

    /// <summary>Returns the methods the host enters the engine at.</summary>
    public IReadOnlySet<MethodDefinition> Entered()
    {
        return new HashSet<MethodDefinition>(
            Options.ExportedMethods.Concat(Options.SelectedMethods ?? Enumerable.Empty<MethodDefinition>())
                .Concat(Options.MethodDepths.Keys),
            ReferenceEqualityComparer.Instance);
    }

    private static T Once<T>(T? current, T value, string name)
        where T : class
    {
        if (value is null) throw new ArgumentNullException(name);
        if (current is not null) throw new InvalidOperationException($"{name} can only be written once and it already "
            + "was.");

        return value;
    }

    private static InvalidOperationException Unwritten(string name)
    {
        return new InvalidOperationException($"{name} is read before the rewrite that writes it ran.");
    }
}
