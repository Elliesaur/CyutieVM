using CyutieVM.Core.Front.Cil;

namespace CyutieVM.CommandLine;

/// <summary>Represents a problem that stops a command and is reported to the user as a message.</summary>
internal sealed class CommandException : Exception
{
    public CommandException(string message)
        : base(message)
    {
    }

    public CommandException(string message, Exception? cause)
        : base(message, cause)
    {
    }

    /// <summary>Creates an exception from a refused argument without the parameter name that .NET adds.</summary>
    public static CommandException FromArgument(ArgumentException refused)
    {
        return new CommandException(refused.Message.Split(" (Parameter")[0]);
    }

    public void Write(TextWriter writer)
    {
        writer.WriteLine(Message);
        for (var cause = InnerException; cause is not null; cause = cause.InnerException)
        {
            var at = cause is UnsupportedIlException { Instruction: { } instruction } ? $" at {instruction}" : "";
            writer.WriteLine($"  because{at}: {cause.Message}");
        }
    }
}
