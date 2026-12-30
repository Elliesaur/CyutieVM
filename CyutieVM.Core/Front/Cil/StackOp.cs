using CyutieVM.Core.Compile.Calls;
using CyutieVM.Core.Compile.Layout;

namespace CyutieVM.Core.Front.Cil;

internal enum StackOp : byte
{
    Nop,
    LdcI4,
    LdcI8,
    LdcR8,
    LdNull,
    Ldstr,
    Dup,
    Pop,
    LdLoc,
    StLoc,
    LdArg,
    StArg,
    LdArgA,

    LdLocA,
    Add,
    Sub,
    Mul,
    Div,
    Rem,
    And,
    Or,
    Xor,
    Not,
    Shl,

    /// <summary>Shifts right and fills with zeros. The ISA has no other right shift.</summary>
    Shr,
    Neg,
    Ceq,
    Clt,
    Cgt,
    CltUn,
    CgtUn,
    Br,
    BrTrue,
    BrFalse,
    Blt,
    Ble,
    Call,
    CallVirt,
    Ret,
    LdInd,
    StInd,
    LdFld,
    StFld,
    LdFlda,
    NewObj,
    NewArr,
    LdElem,
    StElem,
    LdLen,
    CastClass,
    IsInst,
    Box,
    Unbox,
    Throw,
    Rethrow,
    Leave,
    EndFinally,
    EndFilter,
    MkRefAny,
    RefAnyVal,
    RefAnyType,

    /// <summary>Reads the receiver's identity key from its header.</summary>
    GetType,

    /// <summary>Pushes the identity token of T. The payload is a <see cref="TypeTokenInfo" />.</summary>
    Typeof,

    /// <summary>Allocates and constructs T from its token. The payload is an <see cref="ActivatorInfo" />.</summary>
    Activator,

    /// <summary>
    ///     Pops a length and allocates a block as <c>newarr</c> does. Pushes a pointer past the length header and then
    ///     the length.
    /// </summary>
    SpanNew,

    /// <summary>Reads <c>span[index]</c> with a bounds check.</summary>
    SpanGet,

    /// <summary>Writes <c>span[index] = value</c> with a bounds check. Pops value, index, length and pointer.</summary>
    SpanSet
}
