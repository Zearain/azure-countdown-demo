namespace CountdownWidget.Services;

public class CountdownCalculator(TimeProvider timeProvider)
{
    public TimeSpan Remaining(DateTimeOffset targetUtc)
    {
        var remaining = targetUtc - timeProvider.GetUtcNow();
        return remaining < TimeSpan.Zero ? TimeSpan.Zero : remaining;
    }
}
