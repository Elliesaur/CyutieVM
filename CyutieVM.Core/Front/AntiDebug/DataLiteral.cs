using AsmResolver.DotNet;
using AsmResolver.PE.DotNet.Cil;

namespace CyutieVM.Core.Front.AntiDebug;

/// <summary>A literal that only ever reaches data.</summary>
/// <param name="Method">The method that loads it.</param>
/// <param name="Literal">The instruction that loads it.</param>
/// <param name="FollowsNumber">
///     Whether the literal is the second operand of integer arithmetic. The first one is then on the stack below it.
/// </param>
internal readonly record struct DataLiteral(MethodDefinition Method, CilInstruction Literal, bool FollowsNumber);
