using System;
using System.IO;
using System.Net;
using System.Threading.Tasks;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.AspNetCore.Http;
using SocialMediaPlatform.Business.Interfaces;

namespace SocialMediaPlatform.Business.Services;

// Stores files in an S3-compatible bucket (Cloudflare R2 in production).
public class S3FileStorageService : IFileStorageService
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucketName;
    private readonly string _publicBaseUrl;

    public S3FileStorageService(IAmazonS3 s3, string bucketName, string publicBaseUrl)
    {
        _s3 = s3;
        _bucketName = bucketName;
        _publicBaseUrl = publicBaseUrl.TrimEnd('/');
    }

    public async Task<string> UploadFileAsync(IFormFile file)
    {
        var key = Guid.NewGuid() + Path.GetExtension(file.FileName);

        await using var stream = file.OpenReadStream();
        var request = new PutObjectRequest
        {
            BucketName = _bucketName,
            Key = key,
            InputStream = stream,
            ContentType = file.ContentType,
            // R2 doesn't support the SDK's streaming signature and default checksums
            DisablePayloadSigning = true,
            DisableDefaultChecksumValidation = true
        };
        // file names are unique and never change, so clients can cache them forever
        request.Headers.CacheControl = "public, max-age=31536000, immutable";

        await _s3.PutObjectAsync(request);

        return $"{_publicBaseUrl}/{key}";
    }

    public async Task<bool> DeleteFileAsync(string fileUrl)
    {
        // only files from this bucket can be deleted
        if (!fileUrl.StartsWith(_publicBaseUrl + "/"))
            return false;

        var key = fileUrl.Substring(_publicBaseUrl.Length + 1);
        try
        {
            var response = await _s3.DeleteObjectAsync(_bucketName, key);
            return response.HttpStatusCode == HttpStatusCode.NoContent;
        }
        catch (AmazonS3Exception)
        {
            return false;
        }
    }
}
