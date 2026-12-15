using FamilyFinance.Ui.Controls;

namespace FamilyFinance.Ui.Tests;

/// <summary>The 3D pie paints back to front, so a lifted slice never covers the pie it was lifted from.</summary>
public sealed class PieChartTests
{
    private const double Back = -Math.PI / 2;   // top of the screen, farthest away
    private const double Front = Math.PI / 2;   // bottom of the screen, nearest
    private const double Side = 0.1;            // right, a little toward the viewer

    [Fact]
    public void ALiftedBackSlice_KeepsItsPlace_BehindTheRest()
    {
        var order = PieChart3D.PaintOrder([(Front, false), (Back, true), (Side, false)]);

        Assert.Equal([1, 2, 0], order);
    }

    [Fact]
    public void ALiftedFrontSlice_IsPaintedLast_AboveItsNeighbours()
    {
        var order = PieChart3D.PaintOrder([(Front, false), (Back, false), (Side, true)]);

        Assert.Equal([1, 0, 2], order);
    }

    [Theory]
    [InlineData(0.27, true)]   // a quarter of the pie: the share fits
    [InlineData(0.06, true)]
    [InlineData(0.02, false)]  // a sliver: the share stays only in the list
    public void TheShare_IsWrittenOnlyOnSlicesWideEnough(double share, bool fits)
    {
        Assert.Equal(fits, PieChart3D.ShareFits(share * 2 * Math.PI, 0.62 * 170, textWidth: 26, textHeight: 16));
    }

    [Theory]
    [InlineData(Math.PI, true, false)]       // a slice starting on the left: its start face looks toward the viewer
    [InlineData(0.0, false, true)]           // a slice starting on the right: its end face would
    [InlineData(-Math.PI / 2 + 0.2, false, true)]
    public void OnlyTheCutFacesTurnedToTheViewer_AreDrawn(double angle, bool start, bool end)
    {
        Assert.Equal(start, PieChart3D.StartWallFacesViewer(angle));
        Assert.Equal(end, PieChart3D.EndWallFacesViewer(angle));
    }
}
