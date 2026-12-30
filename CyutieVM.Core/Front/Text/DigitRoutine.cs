namespace CyutieVM.Core.Front.Text;

internal static class DigitRoutine
{
    private const int MostPowers = 20;

    public static int WriteMagnitude(ulong value, char[] run, int at)
    {
        var powers = new ulong[MostPowers];
        powers[0] = 1UL;

        var count = 1;
        var power = 1UL;
        while (true)
        {
            // A product below its input has overflowed 64 bits.
            var next = (power << 3) + (power << 1);
            if (next < power || next > value) break;

            powers[count] = next;
            count++;
            power = next;
        }

        for (var index = count - 1; index >= 0; index--)
        {
            var place = powers[index];
            var digit = 0;
            while (value >= place)
            {
                value -= place;
                digit++;
            }

            run[at] = (char)('0' + digit);
            at++;
        }

        return at;
    }

    public static int WriteSigned(long value, char[] sign, char[] run, int at)
    {
        if (value < 0)
            for (var i = 0; i < sign.Length; i++)
            {
                run[at] = sign[i];
                at++;
            }

        var magnitude = value < 0 ? unchecked((ulong)-value) : (ulong)value;

        return WriteMagnitude(magnitude, run, at);
    }

    public static int MagnitudeLength(ulong value)
    {
        var count = 1;
        var power = 1UL;
        while (true)
        {
            var next = (power << 3) + (power << 1);
            if (next < power || next > value) break;

            count++;
            power = next;
        }

        return count;
    }
}
