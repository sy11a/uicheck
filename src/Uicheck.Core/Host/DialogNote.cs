namespace Uicheck.Core.Host;

/// <summary>
/// One native dialog that came: the next answer of the session says it once.
/// </summary>
/// <param name="Type">The type of the dialog.</param>
/// <param name="Tab">The name of the tab of its page.</param>
/// <param name="Message">The message of the dialog, quoted as page text.</param>
/// <param name="Accepted">True when it was accepted, false when it was dismissed.</param>
/// <param name="Armed">True when an arm answered it.</param>
internal sealed record DialogNote(string Type, string Tab, string Message, bool Accepted, bool Armed);
