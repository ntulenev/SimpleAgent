using System.Collections.Frozen;
using System.Globalization;

namespace SimpleAgent.Models.Measurements;

/// <summary>A conversion of a decimal quantity between two defined units of the same dimension.</summary>
public sealed class UnitConversion
{
    private UnitConversion(decimal quantity, Unit source, decimal value, Unit target)
    {
        _source = source;
        _target = target;
        Value = value;
        Equation = $"{Number(quantity)} {source.Symbol} → {Number(value)} {target.Symbol}";
    }

    /// <summary>Converts a quantity using the catalog's reference scales and temperature origins.</summary>
    /// <param name="quantity">The numeric value in the source unit.</param>
    /// <param name="from">The exact source symbol in the catalog.</param>
    /// <param name="to">The exact destination symbol in the same dimension.</param>
    public static UnitConversion Convert(decimal quantity, string from, string to)
    {
        var source = Resolve(from);
        var target = Resolve(to);
        if (source.Reference != target.Reference)
        {
            throw new FormatException($"Cannot convert {from} to {to}: they measure different quantities.");
        }

        if (source.Reference == KELVIN && quantity < source.Zero)
        {
            throw new FormatException($"An absolute temperature cannot be below {Number(source.Zero)} {from}.");
        }

        decimal value = quantity;
        if (source != target)
        {
            decimal numerator = source.Scale * target.Divisor;
            decimal denominator = target.Scale * source.Divisor;
            value = MeasurementScale.Apply(quantity, source.Zero, target.Zero, numerator, denominator);
        }

        return new UnitConversion(quantity, source, value, target);
    }

    private static Unit Resolve(string symbol) =>
        _units.TryGetValue(symbol, out var unit) ? unit :
        throw new FormatException($"Unknown unit '{symbol}'. Select a symbol from the unit_convert catalog.");

    private static string Number(decimal value) => value.ToString("G29", CultureInfo.InvariantCulture);

    /// <summary>Gets the canonical symbols used by the tool schema.</summary>
    public static IEnumerable<string> Symbols => _units.Keys.Order(StringComparer.Ordinal);
    /// <summary>Gets the result expressed in the destination unit.</summary>
    public decimal Value { get; }
    /// <summary>Gets the original and converted quantities in invariant notation.</summary>
    public string Equation { get; }
    /// <summary>Gets the applicable unit definitions shown by the inspector.</summary>
    public IEnumerable<string> Rules
    {
        get
        {
            foreach (var unit in new[] { _source, _target }.Distinct())
            {
                if (unit.Symbol != unit.Reference)
                {
                    string scale = unit.Divisor == 1 ? Number(unit.Scale) : $"{Number(unit.Scale)}/{Number(unit.Divisor)}";
                    yield return unit.Zero == 0 ? $"1 {unit.Symbol} = {scale} {unit.Reference}" :
                        $"0 K = {Number(unit.Zero)} {unit.Symbol} · 1 {unit.Symbol} step = {scale} K";
                }
            }
        }
    }

    /// <summary>Defines one unit using a common reference and an affine scale.</summary>
    /// <param name="Symbol">The unit symbol accepted by the tool.</param>
    /// <param name="Reference">The common unit identifying the physical dimension.</param>
    /// <param name="Scale">The numerator of the unit's scale in the reference.</param>
    /// <param name="Divisor">The denominator of the unit's scale in the reference.</param>
    /// <param name="Zero">The value of zero reference units on this unit's scale.</param>
    private sealed record Unit(string Symbol, string Reference, decimal Scale, decimal Divisor = 1, decimal Zero = 0);

    private const string METRE = "m";
    private const string KILOGRAM = "kg";
    private const string LITRE = "L";
    private const string SECOND = "s";
    private const string SQUARE_METRE = "m2";
    private const string KM_PER_HOUR = "km/h";
    private const string KELVIN = "K";
    private const decimal METRES_PER_INCH = 0.0254m;
    private const decimal METRES_PER_FOOT = METRES_PER_INCH * 12;
    private const decimal METRES_PER_MILE = METRES_PER_FOOT * 5280;
    private const decimal KG_PER_POUND = 0.45359237m;
    private static readonly FrozenDictionary<string, Unit> _units = new Unit[]
    {
        new("mm", METRE, 0.001m), new("cm", METRE, 0.01m), new(METRE, METRE, 1),
        new("km", METRE, 1000), new("in", METRE, METRES_PER_INCH), new("ft", METRE, METRES_PER_FOOT),
        new("yd", METRE, METRES_PER_FOOT * 3), new("mi", METRE, METRES_PER_MILE),
        new("mg", KILOGRAM, 0.000001m), new("g", KILOGRAM, 0.001m), new(KILOGRAM, KILOGRAM, 1),
        new("lb", KILOGRAM, KG_PER_POUND), new("oz", KILOGRAM, KG_PER_POUND / 16),
        new("mL", LITRE, 0.001m), new(LITRE, LITRE, 1), new("US gal", LITRE, 3.785411784m),
        new("imp gal", LITRE, 4.54609m),
        new(SECOND, SECOND, 1), new("min", SECOND, TimeSpan.SecondsPerMinute),
        new("h", SECOND, TimeSpan.SecondsPerHour), new("d", SECOND, TimeSpan.SecondsPerDay),
        new(SQUARE_METRE, SQUARE_METRE, 1), new("km2", SQUARE_METRE, 1_000_000),
        new("ft2", SQUARE_METRE, METRES_PER_FOOT * METRES_PER_FOOT), new("ha", SQUARE_METRE, 10_000),
        new(KM_PER_HOUR, KM_PER_HOUR, 1), new("m/s", KM_PER_HOUR, 3.6m), new("mph", KM_PER_HOUR, METRES_PER_MILE / 1000),
        new(KELVIN, KELVIN, 1), new("degC", KELVIN, 1, Zero: -273.15m), new("degF", KELVIN, 5, 9, -459.67m)
    }.ToFrozenDictionary(unit => unit.Symbol, StringComparer.Ordinal);
    private readonly Unit _source;
    private readonly Unit _target;
}
