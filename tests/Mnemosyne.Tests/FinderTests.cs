using Mnemosyne.Core;

namespace Mnemosyne.Tests;

public class FinderTests
{
    [Theory]
    [InlineData("levels", "Levels")]
    [InlineData("LEV", "Levels")]
    [InlineData("gaus blur", "Gaussian Blur")]
    [InlineData("blur gauss", "Gaussian Blur")]
    [InlineData("black white", "Desaturate")]
    [InlineData("levles", "Levels")] // swapped
    [InlineData("gausian", "Gaussian Blur")] // missing
    [InlineData("desatturate", "Desaturate")] // too many
    [InlineData("desaturete", "Desaturate")] // wrong
    [InlineData("size", "Image Size")]
    [InlineData("  brightness/contrast ", "Brightness/Contrast")]
    [InlineData("café", "Cafe")]
    public void Finds_it_first(string typed, string expected)
    {
        (string Name, string Also)[] all = [("Levels", "histogram"), ("Gaussian Blur", "soft smooth"), ("Motion Blur", "speed"), ("Desaturate", "black and white grey"), ("Image Size", "resize"), ("Canvas Size", "border"), ("Brightness/Contrast", "darker"), ("Cafe", "")];
        Assert.Equal(expected, all.Where(a => Finder.Score(typed, a.Name, a.Also) > 0).OrderByDescending(a => Finder.Score(typed, a.Name, a.Also)).First().Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("???")]
    [InlineData("levels banana")] // every word has to fit
    [InlineData("xyz")]
    [InlineData("lxx")] // short words must be right
    public void Finds_nothing(string typed) => Assert.Equal(0, Finder.Score(typed, "Levels", "histogram brighter darker"));

    [Fact]
    public void A_name_counts_more_than_another_word_for_it()
    {
        Assert.True(Finder.Score("crop", "Crop", "trim") > Finder.Score("crop", "Crop to Selection", ""));
        Assert.True(Finder.Score("crop", "Crop to Selection", "") > Finder.Score("crop", "Image Size", "crop"));
    }

    [Fact]
    public void Odd_text_does_no_harm()
    {
        var random = new Random(5);
        const string letters = "abel sv/é\u0301\ud83d"; // the last one is half an emoji
        string Text() => new([.. Enumerable.Range(0, random.Next(9)).Select(_ => letters[random.Next(letters.Length)])]);
        for (int i = 0; i < 20000; i++) Assert.True(Finder.Score(Text(), Text(), Text()) >= 0);
    }
}
