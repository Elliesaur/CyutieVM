using AsmResolver.DotNet;

namespace CyutieVM.Core.Compile.Layout;

/// <summary>Why a static gets no cell and which kept method reads it as a field.</summary>
internal sealed record ContestedStatic(MethodDefinition? Method, string Reason)
{
    public string Account => Method is { } kept
        ? $"'{kept.FullName}' is kept as CLR code because {Reason}. That method reads it as a real field and that is "
          + "its one home"
        : "a method kept as CLR code reads it as a real field and that is its one home";
}
