namespace PicoFan.Core.FanControl;

public static class SourceExpressionParser
{
    private static readonly HashSet<string> Identifiers = new(StringComparer.OrdinalIgnoreCase)
    {
        "cpu", "gpu", "motherboard", "ram"
    };

    public static SourceExpression Parse(string expression)
    {
        if (TryParse(expression, out var parsed, out var error))
        {
            return parsed;
        }

        throw new FormatException(error);
    }

    public static bool TryParse(string? expression, out SourceExpression parsed, out string error)
    {
        parsed = SourceExpression.Identifier("cpu");
        error = "";

        if (string.IsNullOrWhiteSpace(expression))
        {
            error = "source expression is required.";
            return false;
        }

        var text = expression.Trim().Replace(" ", "", StringComparison.Ordinal);
        if (Identifiers.Contains(text))
        {
            parsed = SourceExpression.Identifier(text.ToLowerInvariant());
            return true;
        }

        if (!text.StartsWith("max(", StringComparison.OrdinalIgnoreCase) || !text.EndsWith(')'))
        {
            error = "unsupported source expression. Use cpu, gpu, motherboard, ram, or max(...).";
            return false;
        }

        var inner = text[4..^1];
        if (inner.Length == 0)
        {
            error = "max() requires at least one argument.";
            return false;
        }

        if (inner.Contains('(') || inner.Contains(')'))
        {
            error = "nested functions are not supported.";
            return false;
        }

        var args = new List<SourceExpression>();
        foreach (var part in inner.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!Identifiers.Contains(part))
            {
                error = $"unsupported source identifier '{part}'.";
                return false;
            }

            args.Add(SourceExpression.Identifier(part.ToLowerInvariant()));
        }

        if (args.Count == 0)
        {
            error = "max() requires at least one argument.";
            return false;
        }

        parsed = SourceExpression.Max(args);
        return true;
    }
}
