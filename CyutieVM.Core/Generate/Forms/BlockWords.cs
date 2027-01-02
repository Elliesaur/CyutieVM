namespace CyutieVM.Core.Generate.Forms;

/// <summary>Specifies how the words of a block are kept.</summary>
internal enum BlockWords
{
    /// <summary>Keeps each word as it is in a field of its own.</summary>
    Plain,

    /// <summary>Splits each word over two objects every time it is written.</summary>
    Halved,

    /// <summary>Keeps the words in an array and gives them other places after a number of writes.</summary>
    Seated
}
