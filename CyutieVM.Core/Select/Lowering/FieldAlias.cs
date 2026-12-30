using CyutieVM.Core.Front.Structs;

namespace CyutieVM.Core.Select.Lowering;

internal readonly record struct FieldAlias(object Receiver, StructShape Shape, StructField Field);
