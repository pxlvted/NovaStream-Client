namespace NovaStream.Desktop;

internal sealed record EqualizerPreset(string Name, double[] Gains)
{
    public double PreampDb { get; init; }
}

internal sealed record EqualizerSettings
{
    internal static readonly float[] Frequencies = [60, 170, 310, 600, 1000, 3000, 6000, 12000];
    internal static readonly EqualizerPreset[] BuiltInPresets =
    [
        new("Flat", [0, 0, 0, 0, 0, 0, 0, 0]),
        new("Bass boost", [6, 5, 3, 1, 0, 0, 0, 0]),
        new("Vocal", [-2, -1, 0, 1, 3, 4, 2, 0]),
        new("Treble boost", [0, 0, 0, 0, 1, 3, 5, 6]),
        new("Warm", [3, 2, 1, 0, 0, -1, -2, -2]),
        new("V shape", [4, 3, 1, -2, -2, 1, 3, 4])
    ];

    public bool Enabled { get; init; } = true;
    public double[] Gains { get; init; } = new double[Frequencies.Length];
    public double PreampDb { get; init; }
    public string SelectedPreset { get; init; } = "Flat";
    public EqualizerPreset[] CustomPresets { get; init; } = [];

    internal EqualizerSettings Normalize() => this with
    {
        Gains = NormalizeGains(Gains),
        PreampDb = NormalizePreamp(PreampDb),
        SelectedPreset = string.IsNullOrWhiteSpace(SelectedPreset) ? "Flat" : SelectedPreset.Trim(),
        CustomPresets = (CustomPresets ?? []).Where(p => p is { Name.Length: > 0 and <= 40 })
            .Take(30).Select(p => p with { Gains = NormalizeGains(p.Gains), PreampDb = NormalizePreamp(p.PreampDb) }).ToArray()
    };

    internal static double[] NormalizeGains(double[]? gains) => Enumerable.Range(0, Frequencies.Length)
        .Select(i => gains is not null && i < gains.Length && double.IsFinite(gains[i]) ? Math.Clamp(gains[i], -12, 12) : 0)
        .ToArray();

    internal static double NormalizePreamp(double value) => double.IsFinite(value) ? Math.Clamp(value, -12, 12) : 0;
}
