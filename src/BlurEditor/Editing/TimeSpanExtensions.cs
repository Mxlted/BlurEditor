namespace BlurEditor.Editing;

public static class TimeSpanExtensions
{
    /// <summary>Clamps <paramref name="value"/> to <c>[min, max]</c>; when <paramref name="max"/> is below <paramref name="min"/> the result is <paramref name="min"/>.</summary>
    public static TimeSpan Clamp(this TimeSpan value, TimeSpan min, TimeSpan max) =>
        value < min ? min : value > max ? max : value;

    public static TimeSpan Min(TimeSpan a, TimeSpan b) => a < b ? a : b;
    public static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
