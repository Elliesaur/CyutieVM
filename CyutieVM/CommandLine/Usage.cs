using System.Reflection;

namespace CyutieVM.CommandLine;

internal static class Usage
{
    private const string Text =
        """
        usage: CyutieVM <assembly> [count] [--why NAME,...] [--explain-refusals]
               CyutieVM <assembly> -o <output> [options]
               CyutieVM --list-protections
               CyutieVM --verify-artifact <artifact> --authority <pem> [--revocations <crl>]

        Without -o nothing is written. The report says how much of the assembly can be
        virtualized and lists the most common reasons for the rest, count of them (25).

        Selection
          --types A,B                   virtualize only these types
          --methods T.M,T.M             virtualize only these methods
          --config PATH                 read the options from a TOML file

        Keys
          --mark ID                     licensee identifier for the watermark and the keys
          --licence PFX                 build under a licence. Its licensee is the mark
          --licence-password PW         the password the licence file is encrypted with
          --authority PEM               the authority's certificates a licence is checked against
          --revocations CRL             the authority's revocation list
          --nonce HEX                   fix the build nonce to make the build reproducible
          --emit-recipe PATH            write the mark, nonce and input to a TOML file

        Engine
          --engine generated|bench      the backend (generated)
          --depth D                     run the engine inside D more engines
          --deepen T.M=L,...            put the named methods at a deeper level
          --offload T.M,...             run the named calcs of the runtime at a level
          --offload-level L             how many interpreters sit above them (1)
          --variant N                   split the program across N variants
          --instrumentation [loud|silent]
                                        react to a rewriter or profiler (loud)

        Protections
          --protections NAME[/STAGE][:TIMES],...
                                        the protections to run (all). See --list-protections
          --without NAME,...            the protections to leave out
          --rounds N                    run the repeatable protections N times
          --mislead                     use convincing names that are all wrong
          --art                         let the names form a picture. Bench engine only
          --no-harden                   use the cheapest lowering instead of the hardened one
          --hardening-budget X          --mba-budget N
          --hashed-equality-budget N    --constant-budget N
          --disperse N                  --opaque-edges N
          --round-trip-passes N
          --foldable NAME,...|all       forms a simplifier removes (off by default):
                                        identity-predicates, linear-rewrites, zero-terms,
                                        respelled-arms, literal-pairs, body-splits

        Anti-debug
          --anti-debug light|normal|heavy
          --anti-debug-readers hooks,tracer,profiler,integrity,debugger,executor,layout,cpu
          --anti-debug-keyed METHOD     key one method's constants on what the readers find

        Binding to the file
          --strict-binding [linux|windows]
                                        bind the output to its file more strongly. It then only runs on x64
                                        of that system (linux) and the .NET version the input targets

        Start up
          --no-compile-ahead            do not compile the engine on other threads as the program starts

        Native AOT
          --aot                         the output is published with Native AOT. It then never reads its
                                        own assembly or IL

        Parser tricks
          --parser-tricks NAME,...|all  make metadata readers fail on the output (off by default)

        Password guarded code
          --secret TEXT                 the password
          --secret-guard M,...          the methods encrypted under it
          --secret-unlock METHOD        the method that takes the password at run time
          --secret-rounds N             key derivation rounds

        Instruction set
          --instruction-set machine|chosen
          --nesting forwarded|true
          --withhold NAME,...           --fusion-positions N
          --level-bodies N              --level-opcodes encoded|canonical
          --metamorphic                 --regions-in-the-clear

        Build
          --compile-threads N           worker threads (half the cores)
          --help                        print this text
          --version                     print the version
        """;

    public static string Version =>
        typeof(Usage).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    public static void Write(TextWriter writer)
    {
        writer.WriteLine(Text);
    }
}
