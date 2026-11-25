using System.Drawing;
using System.Drawing.Imaging;

namespace Earshot.Host.Infrastructure;

/// <summary>
/// Bitmaps to bytes. Saving with just a format looks for its encoder the first time, and two threads that do it at once can
/// break each other. Here they are found once, before anybody uses them.
/// </summary>
internal static class ImageEncoding
{
    private static readonly ImageCodecInfo[] Encoders = ImageCodecInfo.GetImageEncoders();
    private static readonly ImageCodecInfo Png = Encoders.First(c => c.FormatID == ImageFormat.Png.Guid);
    private static readonly ImageCodecInfo Jpeg = Encoders.First(c => c.FormatID == ImageFormat.Jpeg.Guid);

    public static byte[] ToPng(Bitmap bitmap)
    {
        using var stream = new MemoryStream();
        bitmap.Save(stream, Png, null);
        return stream.ToArray();
    }

    public static byte[] ToJpeg(Bitmap bitmap, long quality)
    {
        using var stream = new MemoryStream();
        using var parameters = new EncoderParameters(1);
        parameters.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, quality);
        bitmap.Save(stream, Jpeg, parameters);
        return stream.ToArray();
    }
}
