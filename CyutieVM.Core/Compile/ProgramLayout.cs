using CyutieVM.Core.Compile.Calls;

namespace CyutieVM.Core.Compile;

internal sealed record ProgramLayout(
    CompiledMethod Compiled,
    IReadOnlyList<int> BaseAddresses,
    IReadOnlyList<CallConvention> Conventions);
