namespace CyutieVM.Core.Compile.Options;

internal static class AntiDebugNames
{
    public static AntiDebugLevel Level(string named)
    {
        return named.Trim() switch
        {
            "off" => AntiDebugLevel.Off,
            "light" => AntiDebugLevel.Light,
            "normal" => AntiDebugLevel.Normal,
            "heavy" => AntiDebugLevel.Heavy,
            _ => throw new NotSupportedException(
                $"'{named}' is not an anti-debug level. It is 'off', 'light', 'normal' or 'heavy'.")
        };
    }

    /// <summary>Parses a list of reader names. The name 'all' selects every reader.</summary>
    public static AntiDebugReaders Readers(IEnumerable<string> named)
    {
        var readers = AntiDebugReaders.None;
        foreach (var one in named)
            readers |= one.Trim() switch
            {
                "all" => AntiDebugReaders.All,
                "hooks" => AntiDebugReaders.Hooks,
                "tracer" => AntiDebugReaders.Tracer,
                "profiler" => AntiDebugReaders.Profiler,
                "integrity" => AntiDebugReaders.Integrity,
                "debugger" => AntiDebugReaders.Debugger,
                "executor" => AntiDebugReaders.Executor,
                "layout" => AntiDebugReaders.Layout,
                "cpu" => AntiDebugReaders.Cpu,
                _ => throw new NotSupportedException(
                    $"'{one}' is not an anti-debug reader. The readers are 'hooks', 'tracer', 'profiler', 'integrity', "
                    + "'debugger', 'executor', 'layout' or 'cpu'. Pass 'all' for every one.")
            };

        if (readers == AntiDebugReaders.None)
            throw new NotSupportedException("The anti-debug reader list is empty. Turn anti-debug off instead.");

        return readers;
    }

    /// <summary>Writes the readers of a set in a fixed order.</summary>
    public static string Text(AntiDebugReaders readers)
    {
        List<string> named = [];
        if ((readers & AntiDebugReaders.Hooks) != 0) named.Add("hooks");
        if ((readers & AntiDebugReaders.Tracer) != 0) named.Add("tracer");
        if ((readers & AntiDebugReaders.Profiler) != 0) named.Add("profiler");
        if ((readers & AntiDebugReaders.Integrity) != 0) named.Add("integrity");
        if ((readers & AntiDebugReaders.Debugger) != 0) named.Add("debugger");
        if ((readers & AntiDebugReaders.Executor) != 0) named.Add("executor");
        if ((readers & AntiDebugReaders.Layout) != 0) named.Add("layout");
        if ((readers & AntiDebugReaders.Cpu) != 0) named.Add("cpu");

        return named.Count == 0 ? "none" : string.Join(", ", named);
    }
}
