namespace Uicheck.Core.Tests.Park;

// A clock that always says the same instant: small tests never read the system clock.
internal sealed class FixedTimeProvider : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
}
