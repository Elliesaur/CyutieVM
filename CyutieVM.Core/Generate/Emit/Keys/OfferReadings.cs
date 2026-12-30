using System.Buffers.Binary;
using AsmResolver.DotNet;
using CyutieVM.Core.Compile.ParserTricks;

namespace CyutieVM.Core.Generate.Emit.Keys;

/// <summary>
///     Reads values the runtime gets from the parser tricks. A file without a trick cannot give its value.
/// </summary>
internal sealed class OfferReadings
{
    private const string Purpose = "trick-offer";

    private readonly IlTarget _target;
    private readonly KeySchedule _keys;
    private readonly IReadOnlyDictionary<OfferKind, MethodDefinition> _takes;
    private readonly CallForms _calls;
    private readonly List<OfferSite> _sites = [];

    public OfferReadings(
        IlTarget target, KeySchedule keys, IReadOnlyDictionary<OfferKind, MethodDefinition> takes, CallForms calls)
    {
        _target = target;
        _keys = keys;
        _takes = takes;
        _calls = calls;
    }

    public IReadOnlyList<OfferSite> Sites => _sites;

    public OfferSite Add(OfferKind kind)
    {
        var drawn = _keys.Subkey($"{Purpose}/{_sites.Count}/v1", FactSite.DrawnBytes);
        var site = new OfferSite(ReadingFields.Known(_target), drawn)
        {
            Kind = kind,
            Takes = _calls.Copy(_takes[kind], FactSite.FormOf(drawn)),
            Holder = _target.Holder,
            Tokens = DataRecord.Declare(_target, OfferSite.AtOnce * sizeof(long)),
            Record = ReadingFields.Record(_target)
        };
        _sites.Add(site);

        return site;
    }

    /// <summary>Deals the offers to the sites. Every trick gives one offer before any trick gives a second.</summary>
    public void Fill(IReadOnlyList<TrickOffer> offers, ImageFacts image, Func<FieldDefinition, byte[]> data)
    {
        foreach (var sites in _sites.GroupBy(site => site.Kind))
        {
            var values = offers.Where(offer => offer.Kind == sites.Key)
                .Select(offer => (offer.Trick, Value: offer.Resolve(image)))
                .Where(offer => offer.Value is not null)
                .GroupBy(offer => offer.Trick)
                .SelectMany(trick => trick.Select((offer, at) => (offer.Value, At: at)))
                .OrderBy(offer => offer.At)
                .Select(offer => offer.Value!)
                .ToList();
            var next = 0;
            foreach (var site in sites)
            {
                var tokens = data(site.Tokens);
                List<ulong> numbers = [];
                for (var at = 0; at < OfferSite.AtOnce && values.Count > 0; at++)
                {
                    var value = values[next++ % values.Count];
                    BinaryPrimitives.WriteInt64LittleEndian(tokens.AsSpan(at * sizeof(long)), value.Taken);
                    numbers.AddRange(value.Numbers);
                }

                BinaryPrimitives.WriteUInt64LittleEndian(data(site.Record), site.Correct(numbers));
            }
        }
    }
}
