using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>The in-game date's month. Month names from UESP (Lore: Calendar), counting from 0.</summary>
public class GameTimeTests
{
    [Theory]
    [InlineData(0, "Morning Star")]
    [InlineData(11, "Evening Star")]
    [InlineData(12, "12")] // out of range: the number
    [InlineData(-1, "-1")]
    public void A_month_is_named_when_in_range(long index, string month)
    {
        var time = new GameTime("201", index, 17, "10:30", 42.5);

        Assert.Equal(month, time.Month);
        Assert.Equal(index is >= 0 and < 12 ? month : index, time.ToRecord()["month"]);
    }
}
