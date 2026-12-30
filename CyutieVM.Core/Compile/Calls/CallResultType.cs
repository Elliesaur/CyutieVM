using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>Returns the concrete type of a call's result when the body it runs proves one.</summary>
internal delegate int? CallResultType(IMethodDescriptor callee, bool dispatches, int? receiver);
