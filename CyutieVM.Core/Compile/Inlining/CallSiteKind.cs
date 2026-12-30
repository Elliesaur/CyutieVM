namespace CyutieVM.Core.Compile.Inlining;

internal enum CallSiteKind
{
    /// <summary>A direct <c>call</c> or a devirtualized <c>callvirt</c>.</summary>
    ResolvedCall,

    /// <summary>A <c>callvirt</c> whose target is only known at runtime.</summary>
    UnresolvedCallVirt
}
