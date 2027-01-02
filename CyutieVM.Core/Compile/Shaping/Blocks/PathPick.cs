using AsmResolver.DotNet.Signatures;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Compile.Shaping.Blocks;

/// <summary>The code that picks one of the copies of a range.</summary>
/// <param name="Type">The type of that number.</param>
/// <param name="Code">The instructions that leave the number of a copy on the stack.</param>
internal sealed record PathPick(TypeSignature Type, IReadOnlyList<CilInstruction> Code);
