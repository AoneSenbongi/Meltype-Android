// SPDX-License-Identifier: GPL-3.0-or-later
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views.InputMethods;
using Android.Webkit;
using AndroidX.Core.Content;
using Uri = Android.Net.Uri;
using Path = System.IO.Path;

namespace Meltype.Mobile;

[ContentProvider([ClipboardImageProvider.Authority], Exported = false, GrantUriPermissions = true)]
[MetaData("android.support.FILE_PROVIDER_PATHS", Resource = "@xml/clipboard_image_paths")]
public sealed class ClipboardImageProvider : FileProvider
{
    internal const string Authority = "jp.aonesenbongi.meltype.clipboard.images";
}

internal sealed record ClipboardImage(Uri Source, string MimeType)
{
    internal const int MaxBytes = 32 * 1024 * 1024;

    internal static ClipboardImage? From(ClipData? clip)
    {
        if (clip?.Description is not { } description ||
            description.Extras?.GetBoolean("android.content.extra.IS_SENSITIVE", false) == true) return null;
        var type = Enumerable.Range(0, description.MimeTypeCount).Select(description.GetMimeType)
            .FirstOrDefault(mime => mime?.StartsWith("image/", StringComparison.OrdinalIgnoreCase) == true);
        if (type is null) return null;
        for (var i = 0; i < clip.ItemCount; i++)
            if (clip.GetItemAt(i)?.Uri is { Scheme: "content" } uri) return new ClipboardImage(uri, type);
        return null;
    }

    internal bool IsAcceptedBy(EditorInfo? editor) =>
        editor?.ContentMimeTypes?.Any(type =>
            ClipDescription.CompareMimeTypes(MimeType, type) ||
            MimeType == "image/*" && type.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) == true;

    internal Bitmap? Preview(Context context, int size)
    {
        var resolver = context.ContentResolver!;
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            using var image = ImageDecoder.CreateSource(resolver, Source);
            using var listener = new ThumbnailSize(size);
            return ImageDecoder.DecodeBitmap(image, listener);
        }

        using var bounds = new BitmapFactory.Options { InJustDecodeBounds = true };
        using (var stream = resolver.OpenInputStream(Source))
        {
            if (stream is null) return null;
            BitmapFactory.DecodeStream(stream, null, bounds);
        }
        if (bounds.OutWidth <= 0 || bounds.OutHeight <= 0) return null;

        var sample = 1;
        while (Math.Max(bounds.OutWidth, bounds.OutHeight) / sample > 2 * size) sample *= 2;
        using var source = resolver.OpenInputStream(Source);
        using var options = new BitmapFactory.Options { InSampleSize = sample };
        return source is null ? null : BitmapFactory.DecodeStream(source, null, options);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android28.0")]
    private sealed class ThumbnailSize(int limit) : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            using var size = info.Size;
            var edge = Math.Max(size.Width, size.Height);
            if (edge > limit)
                decoder.SetTargetSize(Math.Max(1, (int)((long)size.Width * limit / edge)),
                    Math.Max(1, (int)((long)size.Height * limit / edge)));
        }
    }

    internal InputContentInfo? Prepare(Context context, EditorInfo editor)
    {
        var resolver = context.ContentResolver!;
        var mime = resolver.GetType(Source) ?? MimeType;
        if (!mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase) || mime.Contains('*') ||
            editor.ContentMimeTypes?.Any(type => ClipDescription.CompareMimeTypes(mime, type)) != true) return null;

        var ext = MimeTypeMap.Singleton?.GetExtensionFromMimeType(mime);
        if (string.IsNullOrEmpty(ext) || !ext.All(char.IsAsciiLetterOrDigit)) return null;
        var folder = Path.Combine(context.CacheDir!.AbsolutePath, "clipboard-images");
        Directory.CreateDirectory(folder);
        foreach (var previous in new DirectoryInfo(folder).EnumerateFiles())
            if (previous.LastWriteTimeUtc < DateTime.UtcNow.AddHours(-1)) previous.Delete();

        var path = Path.Combine(folder, Guid.NewGuid().ToString("N") + "." + ext);
        var prepared = false;
        try
        {
            using var input = resolver.OpenInputStream(Source);
            if (input is null) return null;
            using (var output = File.Create(path))
            {
                var buffer = new byte[64 * 1024];
                int read;
                while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
                {
                    if (output.Length + read > MaxBytes) return null;
                    output.Write(buffer, 0, read);
                }
                if (output.Length == 0) return null;
            }
            var uri = FileProvider.GetUriForFile(context, ClipboardImageProvider.Authority, new Java.IO.File(path));
            if (uri is null) return null;
            var content = new InputContentInfo(uri, new ClipDescription("写真", [mime]), null);
            prepared = true;
            return content;
        }
        finally
        {
            if (!prepared && File.Exists(path)) File.Delete(path);
        }
    }
}
