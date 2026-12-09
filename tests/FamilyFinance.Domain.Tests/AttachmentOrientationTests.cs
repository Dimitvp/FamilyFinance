using FamilyFinance.Domain.Attachments;

namespace FamilyFinance.Domain.Tests;

public sealed class AttachmentOrientationTests
{
    [Fact]
    public void RotateClockwise_TurnsByQuarters_AndWrapsAround()
    {
        var photo = new AttachmentOrientation("mm-1.jpg");
        var seen = new List<int>();

        for (var i = 0; i < 5; i++)
        {
            photo.RotateClockwise();
            seen.Add(photo.Degrees);
        }

        Assert.Equal([90, 180, 270, 0, 90], seen);
    }
}
