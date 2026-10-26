using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using SocialMediaPlatform.Business.Services;
using SocialMediaPlatform.Tests.UnitTestSupport;

namespace SocialMediaPlatform.Tests.UnitTests;

public class S3FileStorageServiceTests
{
    private const string Bucket = "media";
    private const string PublicUrl = "https://media.example.com";

    private readonly Mock<IAmazonS3> _s3 = new(MockBehavior.Strict);
    private readonly S3FileStorageService _sut;

    public S3FileStorageServiceTests()
    {
        // trailing slash on purpose: urls must not end up with "//"
        _sut = new S3FileStorageService(_s3.Object, Bucket, PublicUrl + "/");
    }

    [Fact]
    public async Task UploadFileAsync_ShouldPutObjectInBucket_AndReturnPublicUrl()
    {
        // Arrange
        PutObjectRequest? sent = null;
        _s3.Setup(s => s.PutObjectAsync(It.IsAny<PutObjectRequest>(), It.IsAny<CancellationToken>()))
            .Callback<PutObjectRequest, CancellationToken>((r, _) => sent = r)
            .ReturnsAsync(new PutObjectResponse());

        // Act
        var url = await _sut.UploadFileAsync(TestHelpers.CreateFormFile("photo.jpg"));

        // Assert: the object went to the bucket under a unique key, and the url points to that key.
        sent.Should().NotBeNull();
        sent!.BucketName.Should().Be(Bucket);
        sent.Key.Should().EndWith(".jpg");
        sent.DisablePayloadSigning.Should().BeTrue();
        url.Should().Be($"{PublicUrl}/{sent.Key}");
    }

    [Fact]
    public async Task DeleteFileAsync_ShouldDeleteObjectByKey_WhenUrlBelongsToBucket()
    {
        // Arrange
        _s3.Setup(s => s.DeleteObjectAsync(Bucket, "abc.jpg", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new DeleteObjectResponse { HttpStatusCode = HttpStatusCode.NoContent });

        // Act
        var deleted = await _sut.DeleteFileAsync($"{PublicUrl}/abc.jpg");

        // Assert
        deleted.Should().BeTrue();
    }

    [Fact]
    public async Task DeleteFileAsync_ShouldReturnFalse_WhenUrlIsFromAnotherHost()
    {
        // Act: strict mock -> any call to S3 here would throw
        var deleted = await _sut.DeleteFileAsync("https://elsewhere.com/abc.jpg");

        // Assert
        deleted.Should().BeFalse();
    }
}
