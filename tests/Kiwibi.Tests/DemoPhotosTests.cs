using Kiwibi.Core.Messages;
using Kiwibi.Demo;

namespace Kiwibi.Tests;

/// <summary>Les photos de la caméra virtuelle : de vrais JPEG, assez petits pour un message de carte.</summary>
public class DemoPhotosTests
{
    [Theory]
    [InlineData("person")]
    [InlineData("motion")]
    [InlineData("snapshot")]
    public void Chaque_evenement_a_une_photo_qui_tient_dans_un_message(string type)
    {
        var jpeg = DemoPhotos.For(type);
        Assert.True(jpeg is [0xFF, 0xD8, ..], "un JPEG commence par FF D8");
        Assert.InRange(jpeg.Length, 1_000, 40_000);
        Assert.True(jpeg.Length < DeviceMessages.MaxPhotoBytes);
    }
}
