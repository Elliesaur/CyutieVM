using CyutieVM.Core.Values;

namespace CyutieVM.Core.Front.Structs;

internal sealed record StructField(string Name, int Offset, Width Width, StructShape? Nested);
