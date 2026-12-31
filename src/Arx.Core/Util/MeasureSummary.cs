using System.Globalization;

namespace Arx.Core.Util;

/// <summary>Moyenne, médiane, 95e centile et maximum d'une série de mesures.</summary>
public sealed class MeasureSummary
{
    private readonly List<double> _values = [];

    public int Count => _values.Count;
    public void Add(double value) => _values.Add(value);
    public double Average => _values.Count == 0 ? 0 : _values.Average();
    public double Max => _values.Count == 0 ? 0 : _values.Max();
    public double Median => Percentile(0.5);

    public double Percentile(double fraction)
    {
        if (_values.Count == 0) return 0;
        var sorted = _values.Order().ToArray();
        return sorted[(int)Math.Clamp(Math.Ceiling(fraction * sorted.Length) - 1, 0, sorted.Length - 1)];
    }

    public string Describe(string unit, string format = "0.0") => string.Create(CultureInfo.InvariantCulture,
        $"moyenne {Average.ToString(format, CultureInfo.InvariantCulture)} {unit}, 95 % du temps sous {Percentile(0.95).ToString(format, CultureInfo.InvariantCulture)} {unit}, maximum {Max.ToString(format, CultureInfo.InvariantCulture)} {unit}");
}
