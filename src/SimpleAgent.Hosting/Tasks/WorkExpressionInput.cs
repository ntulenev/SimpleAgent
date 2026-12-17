using SimpleAgent.Models.Tools;

namespace SimpleAgent.Hosting;

/// <summary>Names the documents requested by the planner before binding them to verified reads.</summary>
/// <param name="Operation">Addition or subtraction to perform first.</param>
/// <param name="Left">Left document name.</param>
/// <param name="Right">Right document name.</param>
/// <param name="Divisor">Document supplying the divisor.</param>
internal sealed record WorkExpressionInput(ArithmeticOperation Operation, string Left, string Right, string Divisor);
