namespace Uicheck.Core.Park;

/// <summary>
/// The part of a site layer that a parked test asks for: the category of the test. The core
/// re-checks every answer before it reaches the source of a test.
/// </summary>
public interface IParkLayer
{
    /// <summary>
    /// The category of a parked test, out of the target of its first open step.
    /// </summary>
    /// <param name="openTarget">The target of the first open step, as the journal holds it.</param>
    /// <returns>The category, or null when the target names nothing of the layer.</returns>
    string? Category(string openTarget);
}
