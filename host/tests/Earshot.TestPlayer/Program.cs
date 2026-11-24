// A small player that publishes a Windows media session, so the tests have one of their own to control.
// It plays silence, muted. It writes a line for every change and ends when its input closes.
using System.Buffers.Binary;
using System.Text;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

var list = new MediaPlaybackList();
list.Items.Add(CreateItem("Night Train Home", "The Quiet Platforms"));
list.Items.Add(CreateItem("Salt on the Window", "Marea Baja"));

using var player = new MediaPlayer { IsMuted = true, Volume = 0, AutoPlay = false, Source = list };
player.PlaybackSession.PlaybackStateChanged += (session, _) => Console.WriteLine($"state {session.PlaybackState}");
list.CurrentItemChanged += (_, e) => Console.WriteLine($"item {list.CurrentItemIndex}");
player.Play();
Console.WriteLine("ready");
Console.In.ReadToEnd();

static MediaPlaybackItem CreateItem(string title, string artist)
{
    var item = new MediaPlaybackItem(MediaSource.CreateFromStream(CreateSilence(seconds: 60), "audio/wav"));
    var properties = item.GetDisplayProperties();
    properties.Type = MediaPlaybackType.Music;
    properties.MusicProperties.Title = title;
    properties.MusicProperties.Artist = artist;
    item.ApplyDisplayProperties(properties);
    return item;
}

static IRandomAccessStream CreateSilence(int seconds)
{
    const int rate = 8000;
    var length = rate * 2 * seconds;
    var wav = new byte[44 + length];
    Encoding.ASCII.GetBytes("RIFF").CopyTo(wav, 0);
    BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), 36 + length);
    Encoding.ASCII.GetBytes("WAVEfmt ").CopyTo(wav, 8);
    BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
    BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
    BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
    BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), rate);
    BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), rate * 2);
    BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
    BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
    Encoding.ASCII.GetBytes("data").CopyTo(wav, 36);
    BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), length);
    return new MemoryStream(wav).AsRandomAccessStream();
}
