using AsmResolver.DotNet;

namespace CyutieVM.Core.Select;

/// <summary>Contains the method a written body calls to raise a fault.</summary>
internal sealed record MachineFaults(IMethodDescriptor Raise);
