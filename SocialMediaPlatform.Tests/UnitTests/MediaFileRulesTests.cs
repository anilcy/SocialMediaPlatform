using Microsoft.AspNetCore.Http;
using SocialMediaPlatform.Business.Validation;
using SocialMediaPlatform.Entities.Models;
using SocialMediaPlatform.Tests.UnitTestSupport;

namespace SocialMediaPlatform.Tests.UnitTests;

public class MediaFileRulesTests
{
    // A file that claims a size without allocating it: only Length matters to the rules.
    private static IFormFile FileOfSize(string fileName, string contentType, long length) =>
        new FormFile(Stream.Null, 0, length, "file", fileName)
        {
            Headers = new HeaderDictionary(),
            ContentType = contentType
        };

    [Theory]
    [InlineData("photo.jpg", "image/jpeg")]
    [InlineData("photo.PNG", "image/png")]
    [InlineData("photo.heic", "image/heic")]
    public void Validate_ShouldReturnImage_ForAllowedImages(string fileName, string contentType)
    {
        var type = MediaFileRules.Validate(TestHelpers.CreateFormFile(fileName, contentType: contentType));

        type.Should().Be(MediaType.Image);
    }

    [Fact]
    public void Validate_ShouldReturnVideo_ForMp4()
    {
        var type = MediaFileRules.Validate(TestHelpers.CreateFormFile("clip.mp4", contentType: "video/mp4"));

        type.Should().Be(MediaType.Video);
    }

    [Fact]
    public void Validate_ShouldReject_VideoWhenOnlyImagesAllowed()
    {
        // Profile pictures pass allowVideo: false
        var act = () => MediaFileRules.Validate(
            TestHelpers.CreateFormFile("clip.mp4", contentType: "video/mp4"), allowVideo: false);

        act.Should().Throw<ArgumentException>().WithMessage("Only jpg, png, webp, heic images are allowed.");
    }

    [Theory]
    [InlineData("virus.exe", "application/octet-stream")] // not a media file at all
    [InlineData("photo.jpg", "application/x-msdownload")] // allowed extension, wrong content type
    [InlineData("photo.gif", "image/gif")]                // image, but not an allowed format
    public void Validate_ShouldReject_DisallowedFiles(string fileName, string contentType)
    {
        var act = () => MediaFileRules.Validate(TestHelpers.CreateFormFile(fileName, contentType: contentType));

        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Validate_ShouldReject_EmptyFile()
    {
        var act = () => MediaFileRules.Validate(TestHelpers.CreateFormFile("photo.jpg", content: Array.Empty<byte>()));

        act.Should().Throw<ArgumentException>().WithMessage("File is empty.");
    }

    [Fact]
    public void Validate_ShouldReject_ImageOverSizeLimit()
    {
        var act = () => MediaFileRules.Validate(
            FileOfSize("photo.jpg", "image/jpeg", MediaFileRules.MaxImageBytes + 1));

        act.Should().Throw<ArgumentException>().WithMessage("File is too large. Maximum is 10 MB.");
    }

    [Fact]
    public void Validate_ShouldAccept_VideoLargerThanImageLimit()
    {
        // Videos have their own, bigger limit
        var type = MediaFileRules.Validate(
            FileOfSize("clip.mp4", "video/mp4", MediaFileRules.MaxImageBytes + 1));

        type.Should().Be(MediaType.Video);
    }
}
