namespace CyutieVM.Core.Generate.Meaning;

/// <summary>Classifies a value by how long it lives.</summary>
internal enum LifetimeClass
{
    /// <summary>Lives between operations within one activation.</summary>
    Temporary,

    Activation,

    /// <summary>Obtained at run time. It outlives the activation that obtained it.</summary>
    Dynamic,

    /// <summary>Fixed by the compiler and never written.</summary>
    Constant
}
