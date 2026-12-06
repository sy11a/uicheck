using System.Security.Cryptography;
using Microsoft.Playwright;

namespace Uicheck.Core.Browser;

/// <summary>
/// The seal of the document of a frame across the checks of one command or step: what a read
/// took between two checks with one seal was taken from the one document both checked. The first
/// check with the seal that lets the frame be read marks the frame's document with the mark of
/// the seal, in the frame's isolated world, in the same query that judges it; every later check
/// with the seal asks for that mark in the same way. A document without it is another document
/// than the one marked: the frame loaded a document between the checks (even when it came back to
/// the origin of the page), and is refused as a frame whose document moved to another origin. The
/// main frame of a page is never checked, so never sealed. A seal is for one frame and one flow of
/// work at a time.
/// </summary>
public sealed class FrameSeal
{
    // The bytes of a mark: chance never makes two seals alike.
    private const int MarkBytes = 16;

    /// <summary>
    /// The mark the seal puts on the document it seals: random, in letters and digits only.
    /// </summary>
    internal string Mark { get; } = Convert.ToHexString(RandomNumberGenerator.GetBytes(MarkBytes));

    /// <summary>
    /// The frame whose document the seal marked; null before its first mark.
    /// </summary>
    internal IFrame? Frame { get; set; }
}
