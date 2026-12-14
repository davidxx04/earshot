using System.Drawing;
using System.Drawing.Drawing2D;
using Earshot.Core.Media;
using Earshot.Host.Infrastructure;

namespace Earshot.Host.Media;

/// <summary>
/// Pretend player for tests and development. It stands in for the Windows media controls, so it has no like and no
/// volume, as they do not either.
/// </summary>
public sealed class FakeMediaController : IMediaController, IMediaSessionList, IPlayerApps
{
    private static readonly (string Title, string Artist, string Album, int Seconds, Color From, Color To)[] Tracks =
    [
        ("Night Train Home", "The Quiet Platforms", "Last Departure", 214, Color.FromArgb(242, 106, 61), Color.FromArgb(74, 20, 92)),
        ("Salt on the Window", "Marea Baja", "Lighthouse Keeping", 187, Color.FromArgb(28, 140, 160), Color.FromArgb(8, 32, 60)),
        ("Paper Lanterns", "Ida Solberg", "Small Fires", 251, Color.FromArgb(226, 178, 58), Color.FromArgb(120, 30, 40)),
    ];

    private readonly Lock _lock = new();
    private readonly CoverCache _covers;
    private readonly TimeProvider _clock;
    private int _index;
    private PlaybackState _state = PlaybackState.Paused;
    private double _position;
    private DateTimeOffset _positionAt;
    private bool _shuffle;
    private RepeatMode _repeat;
    private string? _selected;

    public FakeMediaController(CoverCache covers, TimeProvider clock)
    {
        _covers = covers;
        _clock = clock;
        _positionAt = clock.GetUtcNow();
    }

    public event Action? Changed;

    public bool IsAvailable => true;

    /// <summary>Every command received, so tests can check them.</summary>
    public List<MediaCommand> Commands { get; } = [];

    /// <summary>Every app the phone asked to open. None is really opened.</summary>
    public List<string> Opened { get; } = [];

    public IReadOnlyList<PlayerAppInfo> Recent => [new("fake-player", "Fake player")];

    public bool Open(string id)
    {
        lock (_lock)
        {
            Opened.Add(id);
        }
        return id == "fake-player";
    }

    public IReadOnlyList<MediaSessionInfo> Sessions =>
    [
        new("fake-player", "Fake player", _selected == "fake-player"),
        new("fake-browser", "Fake browser", _selected == "fake-browser"),
    ];

    public MediaSnapshot Current
    {
        get
        {
            lock (_lock)
            {
                var track = Tracks[_index];
                return new MediaSnapshot
                {
                    Source = "fake",
                    AppName = "Fake player",
                    Title = track.Title,
                    Artist = track.Artist,
                    Album = track.Album,
                    CoverKey = CoverKey(),
                    State = _state,
                    PositionSeconds = _position,
                    PositionAt = _positionAt,
                    DurationSeconds = track.Seconds,
                    Shuffle = _shuffle,
                    Repeat = _repeat,
                    Can = new MediaCapabilities { PlayPause = true, Next = true, Previous = true, Seek = true, Shuffle = true, Repeat = true },
                };
            }
        }
    }

    public void SelectSession(string? id)
    {
        _selected = id;
        Changed?.Invoke();
    }

    public Task ExecuteAsync(MediaCommand command)
    {
        lock (_lock)
        {
            Commands.Add(command);
            switch (command.Type)
            {
                case MediaCommandType.Play:
                    SetState(PlaybackState.Playing);
                    break;
                case MediaCommandType.Pause:
                    SetState(PlaybackState.Paused);
                    break;
                case MediaCommandType.TogglePlayPause:
                    SetState(_state == PlaybackState.Playing ? PlaybackState.Paused : PlaybackState.Playing);
                    break;
                case MediaCommandType.Next:
                    _index = (_index + 1) % Tracks.Length;
                    SetPosition(0);
                    break;
                case MediaCommandType.Previous:
                    _index = (_index + Tracks.Length - 1) % Tracks.Length;
                    SetPosition(0);
                    break;
                case MediaCommandType.Seek:
                    SetPosition(command.Value ?? 0);
                    break;
                case MediaCommandType.ToggleShuffle:
                    _shuffle = !_shuffle;
                    break;
                case MediaCommandType.ToggleRepeat:
                    _repeat = (RepeatMode)(((int)_repeat + 1) % 3);
                    break;
            }
        }
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    private void SetState(PlaybackState state)
    {
        SetPosition(_state == PlaybackState.Playing ? _position + (_clock.GetUtcNow() - _positionAt).TotalSeconds : _position);
        _state = state;
    }

    private void SetPosition(double seconds)
    {
        _position = Math.Min(seconds, Tracks[_index].Seconds);
        _positionAt = _clock.GetUtcNow();
    }

    /// <summary>Draws a simple cover for the current track.</summary>
    private string CoverKey()
    {
        var url = $"fake:{_index}";
        if (_drawn.TryGetValue(url, out var key))
        {
            return key;
        }
        var track = Tracks[_index];
        using var bitmap = new Bitmap(480, 480);
        using (var graphics = Graphics.FromImage(bitmap))
        using (var background = new LinearGradientBrush(new Rectangle(0, 0, 480, 480), track.From, track.To, 60f))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.FillRectangle(background, 0, 0, 480, 480);
            for (var ring = 0; ring < 6; ring++)
            {
                using var pen = new Pen(Color.FromArgb(120 - ring * 16, 255, 255, 255), 10);
                var size = 80 + ring * 80;
                graphics.DrawArc(pen, 120 - size / 2, 360 - size / 2, size, size, 190 + _index * 30, 150);
            }
        }
        return _drawn[url] = _covers.Put(new CoverImage(ImageEncoding.ToPng(bitmap), "image/png"));
    }

    private readonly Dictionary<string, string> _drawn = [];
}
