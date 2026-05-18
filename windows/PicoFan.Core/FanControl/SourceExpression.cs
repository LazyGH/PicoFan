namespace PicoFan.Core.FanControl;

public sealed class SourceExpression
{
    private readonly string? _identifier;
    private readonly IReadOnlyList<SourceExpression> _maxArgs;

    private SourceExpression(string identifier)
    {
        _identifier = identifier;
        _maxArgs = [];
    }

    private SourceExpression(IReadOnlyList<SourceExpression> maxArgs)
    {
        _maxArgs = maxArgs;
    }

    public static SourceExpression Identifier(string identifier) => new(identifier);
    public static SourceExpression Max(IReadOnlyList<SourceExpression> args) => new(args);

    public SourceEvaluationResult Evaluate(TemperatureSnapshot snapshot)
    {
        if (_identifier is not null)
        {
            var value = _identifier switch
            {
                "cpu" => snapshot.Cpu,
                "gpu" => snapshot.Gpu,
                "motherboard" => snapshot.Motherboard,
                "ram" => snapshot.Ram,
                _ => null
            };

            return value.HasValue && !double.IsNaN(value.Value)
                ? SourceEvaluationResult.Available(value.Value)
                : SourceEvaluationResult.Unavailable;
        }

        double? max = null;
        foreach (var arg in _maxArgs)
        {
            var result = arg.Evaluate(snapshot);
            if (result.IsAvailable)
            {
                max = max.HasValue ? Math.Max(max.Value, result.ValueC) : result.ValueC;
            }
        }

        return max.HasValue ? SourceEvaluationResult.Available(max.Value) : SourceEvaluationResult.Unavailable;
    }
}

public readonly record struct SourceEvaluationResult(bool IsAvailable, double ValueC)
{
    public static SourceEvaluationResult Unavailable { get; } = new(false, 0);
    public static SourceEvaluationResult Available(double valueC) => new(true, valueC);
}
