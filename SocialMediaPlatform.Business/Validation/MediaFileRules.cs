using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.AspNetCore.Http;
using SocialMediaPlatform.Entities.Models;

namespace SocialMediaPlatform.Business.Validation;

// Which files can be uploaded, and how big they can be.
public static class MediaFileRules
{
    public const long MaxImageBytes = 10 * 1024 * 1024;
    public const long MaxVideoBytes = 50 * 1024 * 1024;
    public const int MaxFilesPerPost = 10;

    // Whole-request caps, enforced before the body is read (used by the controllers)
    public const long MaxPostRequestBytes = 100 * 1024 * 1024;
    public const long MaxStoryRequestBytes = MaxVideoBytes + 1024 * 1024;
    public const long MaxProfileRequestBytes = MaxImageBytes + 1024 * 1024;

    private static readonly HashSet<string> ImageExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".jpg", ".jpeg", ".png", ".webp", ".heic" };

    private static readonly HashSet<string> VideoExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".mp4", ".mov" };

    // Throws ArgumentException (-> 400) if the file isn't allowed, otherwise returns its media type.
    // Both the extension and the content type are checked, since the client controls each of them.
    public static MediaType Validate(IFormFile file, bool allowVideo = true)
    {
        var extension = Path.GetExtension(file.FileName);
        var contentType = file.ContentType ?? string.Empty;

        MediaType type;
        if (ImageExtensions.Contains(extension) && contentType.StartsWith("image/"))
            type = MediaType.Image;
        else if (allowVideo && VideoExtensions.Contains(extension) && contentType.StartsWith("video/"))
            type = MediaType.Video;
        else
            throw new ArgumentException(allowVideo
                ? "Only jpg, png, webp, heic images and mp4, mov videos are allowed."
                : "Only jpg, png, webp, heic images are allowed.");

        if (file.Length == 0)
            throw new ArgumentException("File is empty.");

        var maxBytes = type == MediaType.Image ? MaxImageBytes : MaxVideoBytes;
        if (file.Length > maxBytes)
            throw new ArgumentException($"File is too large. Maximum is {maxBytes / 1024 / 1024} MB.");

        return type;
    }
}
