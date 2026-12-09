using System.Globalization;

namespace SimpleAgent.Models.Tools;

/// <summary>A decimal result and its equation, produced by the same arithmetic operation.</summary>
public sealed class Calculation
{
    private Calculation(decimal value, string equation)
    {
        Value = value;
        Equation = equation;
    }

    /// <summary>Evaluates an operation on two decimal operands using invariant notation.</summary>
    /// <param name="operation">The requested arithmetic operation.</param>
    /// <param name="left">The left operand.</param>
    /// <param name="right">The right operand.</param>
    public static Calculation Evaluate(ArithmeticOperation operation, decimal left, decimal right)
    {
        (decimal result, string symbol) = operation switch
        {
            ArithmeticOperation.Add => (left + right, "+"),
            ArithmeticOperation.Subtract => (left - right, "−"),
            ArithmeticOperation.Multiply => (left * right, "×"),
            ArithmeticOperation.Divide when right == 0 => throw new ArithmeticException("Division by zero."),
            ArithmeticOperation.Divide => (left / right, "÷"),
            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
        string equation = string.Create(CultureInfo.InvariantCulture, $"{left} {symbol} {right} = {result}");
        return new Calculation(result, equation);
    }

    /// <summary>Gets the decimal value.</summary>
    public decimal Value { get; }
    /// <summary>Gets the invariant trace equation.</summary>
    public string Equation { get; }
}
