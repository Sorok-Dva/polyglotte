using Polyglotte.Core.Ui;

namespace Polyglotte.Core.Tests.Ui;

public class FontSizeStepsTests
{
    private static readonly int[] Sizes = [12, 14, 16, 18, 20];

    [Theory]
    [InlineData(16, 1, 18)]
    [InlineData(16, -1, 14)]
    [InlineData(20, 1, 20)]  // déjà au maximum
    [InlineData(12, -1, 12)] // déjà au minimum
    [InlineData(17, 1, 18)]  // hors liste : taille suivante
    [InlineData(17, -1, 16)] // hors liste : taille précédente
    [InlineData(30, -1, 20)]
    [InlineData(8, 1, 12)]
    public void Step_MovesToNeighbourSize(int current, int direction, int expected) =>
        Assert.Equal(expected, FontSizeSteps.Step(Sizes, current, direction));
}
