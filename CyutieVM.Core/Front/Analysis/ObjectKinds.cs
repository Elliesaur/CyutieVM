namespace CyutieVM.Core.Front.Analysis;

[Flags]
internal enum ObjectKinds
{
    /// <summary>A null or a value that is not an object.</summary>
    None = 0,

    /// <summary>An object of one of the module's own classes.</summary>
    Own = 1,

    /// <summary>A delegate made by the module or a value whose comparison may reach one.</summary>
    Delegate = 2,

    /// <summary>An array the program makes.</summary>
    EngineArray = 4,

    Boxed = 8,

    String = 16,

    /// <summary>An object the framework made.</summary>
    Host = 32,

    All = Own | Delegate | EngineArray | Boxed | String | Host
}
