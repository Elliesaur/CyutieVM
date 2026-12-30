namespace CyutieVM.Core;

/// <summary>An upper bound on the strength of a build's secret.</summary>
public sealed class SecretStrength
{
    /// <summary>How many bits of entropy the protection claim assumes a secret has.</summary>
    public const double ClaimedBits = 100.0;

    private SecretStrength(int characters, int distinctCharacters, int alphabet, double upperBoundBits)
    {
        Characters = characters;
        DistinctCharacters = distinctCharacters;
        Alphabet = alphabet;
        UpperBoundBits = upperBoundBits;
    }

    /// <summary>Gets how many characters the secret has.</summary>
    public int Characters { get; }

    /// <summary>Gets how many of those characters differ from one another.</summary>
    public int DistinctCharacters { get; }

    /// <summary>Gets how many characters the character classes used by this secret contain in total.</summary>
    public int Alphabet { get; }

    /// <summary>Gets the maximum entropy of this secret in bits.</summary>
    public double UpperBoundBits { get; }

    /// <summary>Gets a value indicating whether even the generous bound is under the claim.</summary>
    public bool IsBelowClaim => UpperBoundBits < ClaimedBits;

    /// <summary>Gets a value indicating whether the secret repeats itself.</summary>
    public bool Repeats => Characters > 3 && DistinctCharacters * 2 <= Characters;

    /// <summary>Measures the strength of a secret given to a build.</summary>
    /// <param name="secret">The characters of the secret.</param>
    /// <returns>An upper bound on its strength.</returns>
    /// <exception cref="ArgumentNullException">Occurs when <paramref name="secret" /> is <c>null</c>.</exception>
    public static SecretStrength Of(string secret)
    {
        if (secret is null) throw new ArgumentNullException(nameof(secret));

        var lower = false;
        var upper = false;
        var digit = false;
        var other = false;
        var distinct = new HashSet<char>();

        foreach (var character in secret)
        {
            distinct.Add(character);
            if (character is >= 'a' and <= 'z') lower = true;
            else if (character is >= 'A' and <= 'Z') upper = true;
            else if (character is >= '0' and <= '9') digit = true;
            else other = true;
        }

        // Counts each used class whole to keep the estimate generous.
        var alphabet = (lower ? 26 : 0) + (upper ? 26 : 0) + (digit ? 10 : 0) + (other ? 33 : 0);

        var bits = alphabet <= 1 ? 0.0 : secret.Length * Math.Log2(alphabet);

        return new SecretStrength(secret.Length, distinct.Count, alphabet, bits);
    }
}
