using System.Numerics;

namespace SimpleAgent.Models.Measurements;

/// <summary>Applies an affine scale with exact intermediates and one final decimal rounding.</summary>
internal static class MeasurementScale
{
    internal static decimal Apply(decimal quantity, decimal sourceZero, decimal targetZero, decimal numerator,
        decimal denominator)
    {
        BigInteger divisor = Scaled(denominator);
        BigInteger scaledResult = (Scaled(quantity) - Scaled(sourceZero)) * Scaled(numerator) +
            Scaled(targetZero) * divisor;
        return ToDecimal(scaledResult, divisor * _precision);
    }

    private static BigInteger Scaled(decimal value)
    {
        decimal whole = decimal.Truncate(value);
        return (BigInteger)whole * _precision + (BigInteger)((value - whole) * (decimal)_precision);
    }

    private static decimal ToDecimal(BigInteger numerator, BigInteger denominator)
    {
        var magnitude = BigInteger.Abs(numerator);
        if (magnitude > _maxCoefficient * denominator)
        {
            throw new OverflowException("The converted value exceeds the decimal range.");
        }

        // Try the finest decimal scale first. Recompute ties from the exact fraction at every scale.
        for (var factor = _precision; factor >= BigInteger.One; factor /= RADIX)
        {
            var coefficient = BigInteger.DivRem(magnitude * factor, denominator, out var remainder);
            int halfway = (remainder + remainder).CompareTo(denominator);
            if (halfway > 0 || (halfway == 0 && !coefficient.IsEven))
            {
                coefficient++;
            }

            if (coefficient <= _maxCoefficient)
            {
                decimal result = (decimal)coefficient / (decimal)factor;
                return numerator.Sign < 0 ? -result : result;
            }
        }

        throw new OverflowException("The converted value exceeds the decimal range.");
    }

    private const int RADIX = 10;
    private const int MAX_DECIMAL_PLACES = 28;
    private static readonly BigInteger _precision = BigInteger.Pow(RADIX, MAX_DECIMAL_PLACES);
    private static readonly BigInteger _maxCoefficient = (BigInteger)decimal.MaxValue;
}
