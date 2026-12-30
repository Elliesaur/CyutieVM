using AsmResolver.DotNet;
using CyutieVM.Core.Front.Metadata.Extensions;

namespace CyutieVM.Core.Front.Structs;

/// <summary>Describes the state a framework base adds to the layout of a dissolved type.</summary>
internal static class FrameworkBaseState
{
    /// <summary>The cell with the message a modelled exception base was constructed with.</summary>
    public const string MessageCell = "<base>message";

    /// <summary>The cell with the inner exception a modelled exception base was constructed with.</summary>
    public const string InnerCell = "<base>inner";

    private static readonly string[] ExceptionCells = [MessageCell, InnerCell];

    // These framework exceptions keep nothing but the message and inner exception their constructors take.
    private static readonly HashSet<string> MessageBases = new(StringComparer.Ordinal)
    {
        "System.Exception", "System.SystemException", "System.ApplicationException",
        "System.InvalidOperationException", "System.NotSupportedException", "System.NotImplementedException",
        "System.FormatException", "System.ArithmeticException", "System.OverflowException",
        "System.DivideByZeroException", "System.InvalidCastException", "System.IndexOutOfRangeException",
        "System.NullReferenceException", "System.ArgumentException", "System.TimeoutException",
        "System.UnauthorizedAccessException", "System.Collections.Generic.KeyNotFoundException",
        "System.IO.IOException", "System.IO.EndOfStreamException"
    };

    public static IReadOnlyList<string> CellsOf(TypeDefinition type)
    {
        for (var current = type; current is not null;)
        {
            if (current.BaseType is null) return [];
            if (current.BaseType is not TypeDefinition declared)
                return IsMessageBase(current.BaseType) ? ExceptionCells : [];

            current = declared;
        }

        return [];
    }

    /// <summary>
    ///     Determines whether a type is a framework exception that keeps only a message and an inner exception.
    /// </summary>
    public static bool IsMessageBase(ITypeDefOrRef? type)
    {
        return type is not null and not TypeDefinition && type.FullName is { } name && MessageBases.Contains(name);
    }

    /// <summary>
    ///     Determines whether a base constructor is the parameterless one of a stateless framework class.
    /// </summary>
    public static bool IsStateless(IMethodDescriptor ctor)
    {
        return ctor.Name == ".ctor"
               && ctor.Signature?.ParameterTypes.Count == 0
               && ctor.DeclaringType is { } declaring
               && (declaring.IsTypeOf("System", "Object") || declaring.IsTypeOf("System", "EventArgs"));
    }

    /// <summary>Determines whether a framework base has state that its members read.</summary>
    public static bool HoldsState(ITypeDefOrRef framework)
    {
        // A fault is made as an exception with its base's state. The runtime makes a delegate from its declaration.
        if (framework.ResolveDefinition() is not { } declared) return true;
        if (declared.IsTypeOf("System", "Object") || declared.IsTypeOf("System", "ValueType")
            || declared.IsTypeOf("System", "Enum") || declared.IsTypeOf("System", "EventArgs")
            || declared.IsTypeOf("System", "Delegate") || declared.IsTypeOf("System", "MulticastDelegate"))
            return false;

        for (TypeDefinition? level = declared; level is not null; level = level.BaseType?.ResolveDefinition())
            if (level.IsTypeOf("System", "Exception"))
                return false;

        return true;
    }

    /// <summary>Determines whether this compiler places a base constructor into cells.</summary>
    public static bool TryBaseConstructorCells(IMethodDescriptor ctor, out IReadOnlyList<string> cells)
    {
        cells = [];
        if (ctor.Name != ".ctor") return false;
        if (!IsMessageBase(ctor.DeclaringType as ITypeDefOrRef)) return false;
        if (ctor.Signature is not { } signature) return false;

        // Other bases' parameterless constructors write their own messages. FaultBaseRewrite passes them to the
        // constructor that takes one.
        var parameters = signature.ParameterTypes;
        if (parameters.Count == 0) return ctor.DeclaringType!.IsTypeOf("System", "Exception");
        if (!parameters[0].IsTypeOf("System", "String")) return false;

        if (parameters.Count == 1)
        {
            cells = [MessageCell];
            return true;
        }

        if (parameters.Count != 2 || !parameters[1].IsTypeOf("System", "Exception")) return false;

        cells = ExceptionCells;
        return true;
    }
}
