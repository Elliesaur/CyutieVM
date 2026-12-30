using CyutieVM.Core.Front.ControlFlow;
using CyutieVM.Core.Front.Ssa;

namespace CyutieVM.Core.Select.Lowering.Terminators;

internal sealed record ConditionalTerminator(
    SsaValue? Condition,
    ComparedValues? Compare,
    Block WhenTrue,
    Block WhenFalse);
