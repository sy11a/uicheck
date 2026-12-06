using Uicheck.Core.Browser;

namespace Uicheck.Core.Tests.Browser;

// The words of a seal of the checks of a frame, as the engine of the check reads them: "mark-" and a mark asks for the
// verdict yes and marks the document, "held-" and a mark asks for yes in a document that holds the mark. A fake whose
// document never changes answers both as it answers yes.
internal static class SealWords
{
    private const string MarkHead = FrameReach.Engine + "=mark-";
    private const string HeldHead = FrameReach.Engine + "=held-";

    // True for the selector of a seal that marks a document.
    public static bool IsMark(string selector) => selector.StartsWith(MarkHead, StringComparison.Ordinal);

    // True for the selector of a seal that asks for its mark.
    public static bool IsHeld(string selector) => selector.StartsWith(HeldHead, StringComparison.Ordinal);

    // True for either selector of a seal.
    public static bool IsSeal(string selector) => IsMark(selector) || IsHeld(selector);

    // The mark of the selector of a seal.
    public static string Mark(string selector) => selector[MarkHead.Length..];
}
