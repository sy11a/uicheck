using Microsoft.Playwright;
using Uicheck.Core.Browser;
using Xunit;

namespace Uicheck.Core.Tests.Browser;

// The copy of a list of frames that the events of the browser change meanwhile: the live list is read inside the copy,
// so a read that the change broke is made again; a place the change left empty is left out; any other failure of the
// read is the caller's.
public sealed class FrameScopeCopyTests
{
    private static IFrame Frame()
    {
        (IFrame frame, _) = FakeBag.Make<IFrame>();
        return frame;
    }

    [Fact]
    public void Copy_AListWithAnEmptyPlace_LeavesItOut()
    {
        IFrame first = Frame();
        IFrame last = Frame();
        IReadOnlyList<IFrame> live = [first, null!, last];

        IFrame[] copy = FrameScope.Copy(() => live);

        Assert.Equal([first, last], copy);
    }

    // A read that the change broke (the list changed while it was enumerated, or a place went under the index) is made
    // again until one holds.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Copy_AReadTheChangeBroke_IsMadeAgain(bool changed)
    {
        IFrame frame = Frame();
        int reads = 0;

        IFrame[] copy = FrameScope.Copy(() =>
        {
            reads++;
            if (reads < 3)
            {
                throw changed ? new InvalidOperationException("changed") : new ArgumentOutOfRangeException(nameof(changed));
            }

            return [frame];
        });

        Assert.Equal([frame], copy);
        Assert.Equal(3, reads);
    }

    // Any other failure of the read is not taken for a change of the list: it reaches the caller after one read.
    [Fact]
    public void Copy_AnotherFailureOfTheRead_ReachesTheCaller()
    {
        int reads = 0;

        _ = Assert.Throws<NotSupportedException>(() => FrameScope.Copy(() =>
        {
            reads++;
            throw new NotSupportedException("other");
        }));
        Assert.Equal(1, reads);
    }
}
