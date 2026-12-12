using EssExplorer.Core.Decoding;
using EssExplorer.Core.Explorer;

namespace EssExplorer.Core.Tests;

/// <summary>The header's play time, read once in Core, and player-made effects kept as fields rather than text.</summary>
public class PlayTimeAndMadeEffectTests
{
    // The load menu's form, "hhh.mm.ss": Save 7's header holds "018.14.42", Save 1's "000.04.38".
    [Theory]
    [InlineData("018.14.42", 18, 14, 42)]
    [InlineData("000.04.38", 0, 4, 38)]
    [InlineData("120.00.00", 120, 0, 0)]
    [InlineData("1234.59.59", 1234, 59, 59)]
    public void Play_time_reads_hours_minutes_and_seconds(string gameDate, int hours, int minutes, int seconds) =>
        Assert.Equal(new TimeSpan(hours, minutes, seconds), PlayTime.Parse(gameDate));

    [Theory]
    [InlineData("")]
    [InlineData("garbled")]
    [InlineData("18.14")]
    [InlineData("018.14.42.1")]
    [InlineData("018.60.00")]
    [InlineData("018.14.60")]
    [InlineData("-18.14.42")]
    [InlineData("018.1a.42")]
    [InlineData("99999999999.00.00")]
    [InlineData(null)]
    public void Play_time_not_in_the_load_menus_form_is_null(string? gameDate) =>
        Assert.Null(PlayTime.Parse(gameDate));

    [Fact]
    public void A_saves_header_and_explorer_record_give_the_time_played()
    {
        var save = Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single();
        var expected = new TimeSpan(18, 14, 42);

        Assert.Equal(expected, SaveFileReader.ReadSave(save).Header.Played);
        Assert.Equal(expected, new ExplorerData().Read(save, ExplorerSections.None).Header.Played);
    }

    // The explorer record's text is Python's: "%s mag %g dur %ds" (tools/python/explorer_data.py).
    [Theory]
    [InlineData("Resist Fire", 13.0, 60, "Resist Fire mag 13 dur 60s")]
    [InlineData("Damage Magicka", 2.5, 0, "Damage Magicka mag 2.5 dur 0s")]
    [InlineData("0003EB1A", 0.1234567, 5, "0003EB1A mag 0.123457 dur 5s")]
    [InlineData("Fortify Smithing", 1234567.0, 30, "Fortify Smithing mag 1.23457e+06 dur 30s")]
    public void A_made_effect_writes_the_explorer_records_text(string name, double magnitude, long duration, string text) =>
        Assert.Equal(text, new MadeEffect(name, magnitude, duration).ExplorerValue);

    [Fact]
    public void Player_made_items_keep_each_effects_name_magnitude_and_duration()
    {
        // Save 7 holds 12 potions; the regression test checks the record's text against the reference.
        var save = Directory.GetFiles(TestData.SavesDir, "Save7_*.ess").Single();
        var potions = new ExplorerData().Read(save).PlayerMade["potion"];

        Assert.Equal(12, potions.Count);
        var effects = potions.SelectMany(p => p.Effects).ToList();
        Assert.All(effects, e => Assert.True(e.Magnitude > 0 && e.Duration >= 0));
        Assert.Contains(effects, e => e is { Name: "0003EB1A", Magnitude: 18, Duration: 60 });
    }
}
