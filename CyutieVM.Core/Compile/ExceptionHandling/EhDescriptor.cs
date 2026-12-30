using CyutieVM.Core.Front.ControlFlow;

namespace CyutieVM.Core.Compile.ExceptionHandling;

internal readonly record struct EhDescriptor(
    int Slot,
    long CatchMask,
    int EnclosingSlot,
    Block HandlerBlock,
    Block? FilterBlock,
    bool IsFinally = false);
