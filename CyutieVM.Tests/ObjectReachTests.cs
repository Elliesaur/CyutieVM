using AsmResolver.DotNet;
using CyutieVM.Core.Front.Analysis;
using Xunit;

namespace CyutieVM.Tests;

public sealed class ObjectReachTests
{
    private static readonly ModuleDefinition Module =
        ModuleDefinition.FromFile(typeof(ObjectReachTests).Assembly.Location);

    private static readonly ObjectReach Reach = ObjectReach.Of(Module);

    [Fact]
    public void AnObjectFieldHoldsOnlyWhatIsStoredIntoIt()
    {
        var held = Reach.Reaching(Field("_clean"));

        Assert.True(held.HasFlag(ObjectKinds.Own));
        Assert.False(held.HasFlag(ObjectKinds.Delegate));
    }

    [Fact]
    public void ADelegateStoredOnAThirdPathReachesTheField()
    {
        Assert.True(Reach.Reaching(Field("_dirty")).HasFlag(ObjectKinds.Delegate));
    }

    [Fact]
    public void AnArrayOfDelegatesHoldsOne()
    {
        Assert.True(Reach.Reaching(Field("_makers")).HasFlag(ObjectKinds.Delegate));
    }

    private static FieldDefinition Field(string name)
    {
        var fixture = Module.GetAllTypes().Single(type => type.Name == nameof(ReachFixture));
        return fixture.Fields.Single(field => field.Name == name);
    }
}

// Both fields receive an object of a module type through two paths and only one receives a delegate.
internal sealed class ReachFixture
{
    private object? _clean;
    private object? _dirty;
    private object? _makers;

    public void First()
    {
        _clean = new ReachMarker();
        _dirty = new ReachMarker();
    }

    public void Second(ReachMarker marker)
    {
        _clean = marker;
        _dirty = marker;
    }

    public void Third()
    {
        Func<int> made = () => 1;
        _dirty = made;
        _makers = new[] { made };
    }

    public bool Holds()
    {
        return _clean is not null && _dirty is not null && _makers is not null;
    }
}

internal sealed class ReachMarker
{
}
