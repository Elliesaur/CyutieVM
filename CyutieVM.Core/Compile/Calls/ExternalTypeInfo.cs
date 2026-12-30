using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Calls;

/// <summary>A framework type the program tests against.</summary>
internal readonly record struct ExternalTypeInfo(ExternalTypeRef Reference, ITypeDefOrRef Descriptor);
