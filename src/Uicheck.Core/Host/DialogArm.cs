namespace Uicheck.Core.Host;

/// <summary>
/// The answer armed for the next native dialog of a session.
/// </summary>
/// <param name="Accept">True to accept the dialog, false to dismiss it.</param>
/// <param name="Text">The text a prompt gets on accept; null for none.</param>
internal sealed record DialogArm(bool Accept, string? Text);
