namespace CyutieVM.Core.Front.Analysis;

internal enum TaintSourceKind
{
    ConsoleRead,

    EntryArgument,

    StreamOrFileRead,

    EnvironmentRead
}
