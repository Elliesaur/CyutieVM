namespace CyutieVM.Core.Front.Structs;

/// <summary>One store a trivial positional struct constructor makes.</summary>
internal sealed record StructCtorStore(StructField Field, int ArgIndex, bool IsZero);
