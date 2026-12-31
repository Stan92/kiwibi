using Kiwibi.Core.Languages;

namespace Kiwibi.Tests;

public sealed class LanguagesTests
{
    [Theory]
    [InlineData("fr", "fr")]
    [InlineData(" EN ", "en")]
    [InlineData("de", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Seules_les_langues_proposees_sont_reconnues(string? code, string? expected) =>
        Assert.Equal(expected, Language.Known(code));
}
