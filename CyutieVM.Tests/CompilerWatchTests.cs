using CyutieVM.Core.Vm;
using Xunit;

namespace CyutieVM.Tests;

public sealed class CompilerWatchTests
{
    [Fact]
    public void NothingIsFoundWhereNobodyInterferes()
    {
        Assert.Equal(RuntimeWatch.Mix(5, 0), CompilerWatch.Compiler(5));
    }
}
