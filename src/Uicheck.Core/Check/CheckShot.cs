namespace Uicheck.Core.Check;

// What one evidence shot of one attempt left (section 2.9): the picture kept under the verdict's
// own directory with its SHA-256, its bytes, the size and the tokens= of the shot's answer; or the
// reason word it was not kept. The controller never opens the picture.
internal sealed class CheckShot(CheckEvidence evidence, int attempt)
{
    internal CheckEvidence Evidence { get; } = evidence;

    internal int Attempt { get; } = attempt;

    // The picture kept; null when it was not.
    internal string? Path { get; init; }

    internal string? Sha256 { get; init; }

    internal long Bytes { get; init; }

    // The size of the element (WxH) and the tokens= estimate of the shot's answer.
    internal string? Size { get; init; }

    internal long? Tokens { get; init; }

    // The reason word of a shot that was not kept; null when it was.
    internal string? Failed { get; init; }
}
