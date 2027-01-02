using CyutieVM.Core.EGraph;
using CyutieVM.Core.Generate.Providers.Activation;
using CyutieVM.Core.Generate.Providers.Boundary;
using CyutieVM.Core.Generate.Providers.Control;
using CyutieVM.Core.Generate.Providers.ExtentAndLifetime;
using CyutieVM.Core.Generate.Providers.Faults;
using CyutieVM.Core.Generate.Providers.Identity;
using CyutieVM.Core.Generate.Providers.Isolation;
using CyutieVM.Core.Generate.Providers.Masking;
using CyutieVM.Core.Generate.Providers.Program;
using CyutieVM.Core.Generate.Providers.Readiness;
using CyutieVM.Core.Generate.Providers.Seed;
using CyutieVM.Core.Generate.Providers.Store;
using CyutieVM.Core.Generate.Providers.Suspension;
using CyutieVM.Core.Generate.Requirements;

namespace CyutieVM.Core.Generate.Forms;

internal sealed class FormCatalog
{
    public static IReadOnlyList<IFormProvider> Providers { get; } =
    [
        new SeedFromKeyBytesProvider(),
        new SplitRecoveryProvider(),
        new FoldedRunsProvider(),
        new ThreeSharesProvider(),
        new TreasureWalkProvider(),
        new FourBandsProvider(),
        new SeparateExtentsProvider(),
        new InterpolatedBandsProvider(),
        new MovingDayProvider(),
        new ConfettiProvider(),
        new RegisterFileAndCellsProvider(),
        new OperandStackAndCellsProvider(),
        new HostLocalsAndCellsProvider(),
        new LocalsByHalvesProvider(),
        new ReshuffledCellsProvider(),
        new AffinePerSiteProvider(),
        new XorRotatePerSiteProvider(),
        new XorAddPerSiteProvider(),
        new ChainPerSiteProvider(),
        new HalvesOverHalvesProvider(),
        new NewCoatProvider(),
        new FreshPaintProvider(),
        new PackedBytesProvider(),
        new BlockClosuresProvider(),
        new PhoneBookProvider(),
        new TwoFacedCodeProvider(),
        new ProgramBodiesProvider(),
        new FragmentedBlocksProvider(),
        new ForwardThreadedBlocksProvider(),
        new StoreTableJumpProvider(),
        new HostLocalJumpProvider(),
        new StoreTurnedJumpProvider(),
        new RollingCodeProvider(),
        new ThreeClocksProvider(),
        new ExplicitFrameBandProvider(),
        new LinkedRecordsProvider(),
        new TornRecordsProvider(),
        new HiddenWayBackProvider(),
        new SeparateResultRecordsProvider(),
        new SeparateResultRecordsProvider(true),
        new CarrierAndClauseTableProvider(),
        new SentinelResultProvider(),
        new ChainBitsSentinelProvider(),
        new TwoLampsProvider(),
        new SecretHandshakeProvider(),
        new StateInCellsProvider(),
        new StateInDynamicRecordProvider(),
        new SealedLetterProvider(),
        new MusicalChairsProvider(),
        new FreeListStateProvider(),
        new NumberedHostCallsProvider(),
        new SelectorEntryProvider(),
        new OneTimeLettersProvider(),
        new BorrowedHandsProvider(),
        new GroupedEntriesProvider(),
        new TaggedWordProvider(),
        new OwnExtentProvider(),
        new MultipliedMarkProvider(),
        new TypesAsPrimesProvider(),
        new TypesOnAMapProvider(),
        new BlockChainedRegionsProvider(),
        new RegionKeysProvider(),
        new TreeChainedRegionsProvider(),
        new BrokenKeyProvider(),
        new RoomByRoomProvider(),
        new StackedBlocksProvider(),
        new FreshBlocksProvider(),
        new PooledBlocksProvider(),
        new TwoNotebooksProvider(),
        new HotDeskingProvider()
    ];

    private readonly Dictionary<Requirement, IFormProvider[]> _byRequirement;

    public FormCatalog(IEnumerable<IFormProvider> providers)
    {
        _byRequirement = Grouped(providers);

        RefuseOneForm();
        RefuseNeedOutsideGraph();
        RefuseConditionalNeed();
        RefuseUnevenCapability();
        RefuseUnevenSettlement();
        RefuseTwoSettlers();
        RefuseUnpublishedNeed();
        RejectUnpublishedCapability();
        RejectRowWithoutMember();
        RefuseUnreachedCapability();
        RefuseUnevenSidedness();
        RefuseUnservedVariantRow();

        Served = [.. FormDependencies.Order.Where(_byRequirement.ContainsKey)];
    }

    /// <summary>Gets the supported requirements in the order they are chosen.</summary>
    public IReadOnlyList<Requirement> Served { get; }

    public static IFormProvider ProviderOf(FormChoice chosen)
    {
        foreach (var provider in Providers)
            if (provider.Requirement == chosen.Requirement
                && string.Equals(provider.Form, chosen.Form, StringComparison.Ordinal))
                return provider;

        throw new FormCompositionException(
            $"No written provider implements {chosen.Requirement} as '{chosen.Form}'.");
    }

    public IReadOnlyList<IFormProvider> ProvidersFor(Requirement requirement)
    {
        return _byRequirement.TryGetValue(requirement, out var forms)
            ? forms
            : throw new FormCompositionException($"No form implements {requirement}.");
    }

    public IFormProvider? Find(Requirement requirement, string form)
    {
        if (!_byRequirement.TryGetValue(requirement, out var forms)) return null;

        foreach (var provider in forms)
            if (string.Equals(provider.Form, form, StringComparison.Ordinal))
                return provider;

        return null;
    }

    /// <summary>Throws when a needed requirement other than Progress has no provider.</summary>
    public void AssertServes(RequirementSet set)
    {
        List<Requirement> unserved = [];
        foreach (var requirement in set.Members)
        {
            if (requirement is Requirement.Progress) continue;

            if (!_byRequirement.ContainsKey(requirement)) unserved.Add(requirement);
        }

        if (unserved.Count > 0)
            throw new FormCompositionException(
                $"No form implements {string.Join(", ", unserved)} that this build's engine must serve.");
    }

    private static Dictionary<Requirement, IFormProvider[]> Grouped(IEnumerable<IFormProvider> providers)
    {
        Dictionary<Requirement, List<IFormProvider>> grouped = new();
        foreach (var provider in providers)
        {
            if (provider is null)
                throw new ArgumentException("A provider in this catalog is null.", nameof(providers));

            if (provider.Requirement is Requirement.Progress)
                throw new FormCompositionException(
                    $"A provider implements Progress as '{provider.Form}' but Progress pins nothing for a form to "
                    + "choose.");

            if (!grouped.TryGetValue(provider.Requirement, out var forms))
            {
                forms = [];
                grouped[provider.Requirement] = forms;
            }

            foreach (var earlier in forms)
                if (string.Equals(earlier.Form, provider.Form, StringComparison.Ordinal))
                    throw new FormCompositionException(
                        $"Two providers serve {provider.Requirement} as '{provider.Form}' and a draw could not tell "
                        + "them apart.");

            forms.Add(provider);
        }

        // Ordering by name keeps the chosen form independent of the order of the registration list.
        Dictionary<Requirement, IFormProvider[]> settled = new();
        foreach (var (requirement, forms) in grouped)
            settled[requirement] = [.. forms.OrderBy(one => one.Form, StringComparer.Ordinal)];

        return settled;
    }

    private void RefuseOneForm()
    {
        foreach (var (requirement, forms) in _byRequirement)
            if (forms.Length == 1)
                throw new FormCompositionException(
                    $"{requirement} has only the form '{forms[0].Form}' and an engine drawing it has chosen nothing.");
    }

    private void RefuseNeedOutsideGraph()
    {
        foreach (var provider in Every())
        foreach (var need in provider.Requires)
        {
            if (FormDependencies.Permits(provider.Requirement, need.Of)) continue;

            throw new FormCompositionException(
                $"The {provider.Requirement} form '{provider.Form}' needs {need} but the dependency graph does not let "
                + $"{provider.Requirement} build on {need.Of}.");
        }
    }

    private void RefuseConditionalNeed()
    {
        foreach (var provider in Every())
        foreach (var need in provider.Requires)
        {
            if (RequirementSet.Always.Contains(need.Of)) continue;

            throw new FormCompositionException(
                $"The {provider.Requirement} form '{provider.Form}' needs {need} but a build has {need.Of} only where "
                + "its program needs it. The need is unmet on every build that does not.");
        }
    }

    private void RefuseUnevenCapability()
    {
        foreach (var (requirement, forms) in _byRequirement)
        foreach (var provider in forms)
        foreach (var capability in provider.Capabilities)
        foreach (var other in forms)
        {
            if (other.Capabilities.Contains(capability)) continue;

            throw new FormCompositionException(
                $"The {requirement} form '{provider.Form}' publishes '{capability}' but the form '{other.Form}' does "
                + $"not. Nothing above {requirement} may rely on it.");
        }
    }

    private void RefuseUnevenSettlement()
    {
        foreach (var (requirement, forms) in _byRequirement)
        foreach (var provider in forms)
        foreach (var operation in provider.PricedOperations)
        foreach (var other in forms)
        {
            if (other.PricedOperations.Contains(operation)) continue;

            throw new FormCompositionException(
                $"The {requirement} form '{provider.Form}' fixes the price of {operation} but the form '{other.Form}' "
                + "does not. The chosen form would decide who prices it.");
        }
    }

    private void RefuseTwoSettlers()
    {
        Dictionary<ENodeOp, Requirement> claimed = new();
        foreach (var requirement in FormDependencies.Order)
        {
            if (!_byRequirement.TryGetValue(requirement, out var forms)) continue;

            foreach (var operation in forms[0].PricedOperations)
            {
                if (claimed.TryAdd(operation, requirement)) continue;

                throw new FormCompositionException(
                    $"{claimed[operation]} and {requirement} both fix the price of {operation}. At most one "
                    + "requirement may price an operation.");
            }
        }
    }

    private void RefuseUnpublishedNeed()
    {
        foreach (var provider in Every())
        foreach (var need in provider.Requires)
        {
            if (!_byRequirement.TryGetValue(need.Of, out var beneath)) continue;

            foreach (var other in beneath)
            {
                if (other.Capabilities.Contains(need.Capability)) continue;

                throw new FormCompositionException(
                    $"The {provider.Requirement} form '{provider.Form}' needs {need} but the {need.Of} form "
                    + $"'{other.Form}' does not publish it.");
            }
        }
    }

    private void RejectUnpublishedCapability()
    {
        foreach (var (requirement, written) in WriterCapabilities.WriterMembers)
        {
            if (!_byRequirement.TryGetValue(requirement, out var forms)) continue;

            foreach (var capability in written.Keys)
            foreach (var provider in forms)
            {
                if (provider.Capabilities.Contains(capability)) continue;

                throw new FormCompositionException(
                    $"'{capability}' is declared for a writer of {requirement} but the form '{provider.Form}' does not "
                    + "publish it. No writer receives it.");
            }
        }
    }

    private void RejectRowWithoutMember()
    {
        foreach (var (requirement, written) in WriterCapabilities.WriterMembers)
        {
            if (!_byRequirement.TryGetValue(requirement, out var forms)) continue;

            var surface = Surfacing(forms[0], requirement);
            foreach (var (capability, members) in written)
            foreach (var member in members)
            {
                if (surface.GetMember(member).Length > 0) continue;

                throw new FormCompositionException(
                    $"'{capability}' is declared as passed to {surface.Name}.{member} of {requirement} but that "
                    + "surface declares no such member.");
            }
        }
    }

    private static Type Surfacing(IFormProvider provider, Requirement requirement)
    {
        foreach (var surface in provider.GetType().GetInterfaces())
            if (string.Equals(surface.Name, $"I{requirement}Form", StringComparison.Ordinal))
                return surface;

        throw new FormCompositionException(
            $"The {requirement} form '{provider.Form}' implements no surface named I{requirement}Form.");
    }

    private void RefuseUnreachedCapability()
    {
        HashSet<string> needed = new(StringComparer.Ordinal);
        foreach (var provider in Every())
        foreach (var need in provider.Requires)
            needed.Add($"{need.Of}/{need.Capability}");

        foreach (var (requirement, forms) in _byRequirement)
        foreach (var capability in forms[0].Capabilities)
        {
            if (needed.Contains($"{requirement}/{capability}")) continue;
            if (WriterCapabilities.HasCapability(requirement, capability)) continue;

            throw new FormCompositionException(
                $"The {requirement} forms publish '{capability}' that no form above needs and no writer of that "
                + "requirement receives. Nothing in this catalog reaches it.");
        }
    }

    private void RefuseUnevenSidedness()
    {
        foreach (var (requirement, forms) in _byRequirement)
        foreach (var provider in forms)
        {
            if (provider.EmitsPerSlot == forms[0].EmitsPerSlot) continue;

            throw new FormCompositionException(
                $"The {requirement} form '{forms[0].Form}' is emitted "
                + $"{(forms[0].EmitsPerSlot ? "once a slot" : "once")} but the form '{provider.Form}' is emitted "
                + $"{(provider.EmitsPerSlot ? "once a slot" : "once")}. The chosen form would decide whether this "
                + "requirement variants.");
        }
    }

    private void RefuseUnservedVariantRow()
    {
        foreach (var (requirement, threaded) in WriterCapabilities.WholeVariants)
        {
            if (!_byRequirement.TryGetValue(requirement, out var forms)) continue;

            if (!forms[0].EmitsPerSlot)
                throw new FormCompositionException(
                    $"{requirement} is emitted once but {threaded.Count} of its capabilities are declared as what the "
                    + "variant threads. Every capability of it already is.");

            foreach (var capability in threaded)
            foreach (var provider in forms)
            {
                if (provider.Capabilities.Contains(capability)) continue;

                throw new FormCompositionException(
                    $"'{capability}' is declared as what the {requirement} variant threads and the form "
                    + $"'{provider.Form}' does not publish it.");
            }
        }
    }

    private IEnumerable<IFormProvider> Every()
    {
        foreach (var forms in _byRequirement.Values)
        foreach (var provider in forms)
            yield return provider;
    }

    public static IStoreForm StoreOf(FormDescription description, string asking)
    {
        var chosen = description.Of(Requirement.Store);

        return ProviderOf(chosen) as IStoreForm
               ?? throw new FormCompositionException(
                   $"The Store form '{chosen.Form}' stores no word and {asking} has nowhere to store what it reads a "
                   + "position out of.");
    }
}
