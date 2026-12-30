namespace CyutieVM.Core.Compile.Options;

/// <summary>What a build changes in the program that the caller gave it. The output of a level is left alone.</summary>
[Flags]
internal enum ProgramChanges
{
    None = 0,

    /// <summary>Writes out and copies loops.</summary>
    Loops = 1,

    /// <summary>Copies stretches and picks one of them in every run.</summary>
    Paths = 2,

    /// <summary>Sets the traps of anti-debug.</summary>
    Traps = 4
}
