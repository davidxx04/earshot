using Earshot.Core.Playback;
using Microsoft.Extensions.Time.Testing;
using static Earshot.Core.Playback.PresenceAction;

namespace Earshot.Tests.Core;

public class PresenceMachineTests
{
    private static readonly PresenceSettings Settings = new(TimeSpan.FromSeconds(20), TimeSpan.FromHours(6), AutoPause: true, SwitchOutput: true);
    private readonly FakeTimeProvider _clock = new(DateTimeOffset.UnixEpoch.AddYears(50));
    private readonly PresenceMachine _machine;

    public PresenceMachineTests() => _machine = new PresenceMachine(_clock, Settings);

    [Fact]
    public void The_first_listener_switches_the_output()
    {
        Assert.Equal([SwitchOutput], _machine.OnListenersChanged(1));
        Assert.Empty(_machine.OnListenersChanged(2));
    }

    [Fact]
    public void Nothing_happens_during_the_grace_period()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Assert.Empty(Wait(19));
    }

    [Fact]
    public void Pauses_and_then_restores_the_output_after_the_grace_period()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Assert.Equal([PauseSource, RestoreOutput], Wait(20));
        Assert.True(_machine.PausedByEarshot);
        Assert.Empty(Wait(60));
    }

    [Fact]
    public void Coming_back_in_time_changes_nothing()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Wait(15);
        Assert.Empty(_machine.OnListenersChanged(1));
        Assert.Empty(Wait(60));
        Assert.False(_machine.PausedByEarshot);
    }

    [Fact]
    public void Losing_one_of_two_listeners_changes_nothing()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(2);
        _machine.OnListenersChanged(1);
        Assert.Empty(Wait(60));
    }

    [Fact]
    public void Switches_the_output_and_then_resumes_when_somebody_comes_back()
    {
        LoseConnection();
        _machine.OnSourceState(playing: false);
        Wait(3600);
        Assert.Equal([SwitchOutput, ResumeSource], _machine.OnListenersChanged(1));
        Assert.False(_machine.PausedByEarshot);
    }

    [Fact]
    public void Does_not_resume_after_the_resume_window()
    {
        LoseConnection();
        _machine.OnSourceState(playing: false);
        Wait(6 * 3600 + 1);
        Assert.Equal([SwitchOutput], _machine.OnListenersChanged(1));
        // The phone still has to explain why the music is stopped.
        Assert.True(_machine.PausedByEarshot);
    }

    [Fact]
    public void Resumes_at_the_edge_of_the_resume_window()
    {
        LoseConnection();
        _machine.OnSourceState(playing: false);
        Wait(6 * 3600);
        Assert.Contains(ResumeSource, _machine.OnListenersChanged(1));
    }

    [Fact]
    public void Does_not_resume_what_the_user_paused()
    {
        _machine.OnListenersChanged(1);
        _machine.OnSourceState(playing: true);
        _machine.OnSourceState(playing: false);
        _machine.OnListenersChanged(0);
        Assert.Equal([RestoreOutput], Wait(20));
        Assert.False(_machine.PausedByEarshot);
        Assert.Equal([SwitchOutput], _machine.OnListenersChanged(1));
    }

    [Fact]
    public void Does_not_pause_what_the_user_pauses_during_the_grace_period()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Wait(10);
        _machine.OnSourceState(playing: false);
        Assert.Equal([RestoreOutput], Wait(10));
        Assert.False(_machine.PausedByEarshot);
    }

    [Fact]
    public void A_late_report_of_playing_does_not_cancel_the_resume()
    {
        LoseConnection();
        _machine.OnSourceState(playing: true); // sent by the player before it processed our pause
        _machine.OnSourceState(playing: false);
        Assert.True(_machine.PausedByEarshot);
        Assert.Contains(ResumeSource, _machine.OnListenersChanged(1));
    }

    [Fact]
    public void If_the_user_plays_by_hand_there_is_nothing_to_resume()
    {
        LoseConnection();
        _machine.OnSourceState(playing: false);
        _machine.OnSourceState(playing: true);
        Assert.False(_machine.PausedByEarshot);
        _machine.OnSourceState(playing: false);
        Assert.DoesNotContain(ResumeSource, _machine.OnListenersChanged(1));
    }

    [Fact]
    public void Pauses_again_the_next_time()
    {
        LoseConnection();
        _machine.OnSourceState(playing: false);
        _machine.OnListenersChanged(1);
        _machine.OnSourceState(playing: true);
        _machine.OnListenersChanged(0);
        Assert.Equal([PauseSource, RestoreOutput], Wait(20));
    }

    [Fact]
    public void Automatic_pause_can_be_disabled()
    {
        _machine.Settings = Settings with { AutoPause = false };
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Assert.Equal([RestoreOutput], Wait(20));
    }

    [Fact]
    public void Output_switching_can_be_disabled()
    {
        _machine.Settings = Settings with { SwitchOutput = false };
        Assert.Empty(_machine.OnListenersChanged(1));
        _machine.OnSourceState(playing: true);
        _machine.OnListenersChanged(0);
        Assert.Equal([PauseSource], Wait(20));
    }

    [Fact]
    public void Release_restores_the_output_only_once()
    {
        _machine.OnListenersChanged(1);
        Assert.Equal([RestoreOutput], _machine.Release());
        Assert.Empty(_machine.Release());
    }

    [Fact]
    public void The_grace_period_can_be_changed()
    {
        _machine.Settings = Settings with { Grace = TimeSpan.FromSeconds(5) };
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Assert.Contains(PauseSource, Wait(5));
    }

    private void ListenAndPlay()
    {
        _machine.OnListenersChanged(1);
        _machine.OnSourceState(playing: true);
    }

    private void LoseConnection()
    {
        ListenAndPlay();
        _machine.OnListenersChanged(0);
        Assert.Contains(PauseSource, Wait(20));
    }

    private IReadOnlyList<PresenceAction> Wait(int seconds)
    {
        _clock.Advance(TimeSpan.FromSeconds(seconds));
        return _machine.Tick();
    }
}

public class ListenerTrackerTests
{
    private readonly ListenerTracker _tracker = new();
    private readonly List<int> _counts = [];
    private readonly List<string> _lost = [];

    public ListenerTrackerTests()
    {
        _tracker.CountChanged += _counts.Add;
        _tracker.ClientLost += _lost.Add;
    }

    [Fact]
    public void A_socket_alone_is_not_a_listener()
    {
        _tracker.SocketOpened("a");
        Assert.Equal(0, _tracker.Count);
        Assert.Empty(_counts);
    }

    [Fact]
    public void A_stream_is_a_listener_even_without_a_socket()
    {
        _tracker.StreamOpened("a");
        Assert.Equal(1, _tracker.Count);
        _tracker.StreamClosed("a");
        Assert.Equal([1, 0], _counts);
    }

    [Fact]
    public void Reconnecting_the_stream_does_not_lose_the_listener()
    {
        _tracker.SocketOpened("a");
        _tracker.SetWantsToListen("a", true);
        _tracker.StreamOpened("a");
        _tracker.StreamClosed("a");
        _tracker.StreamOpened("a");
        Assert.Equal([1], _counts);
    }

    [Fact]
    public void A_dead_socket_ends_the_intention_to_listen()
    {
        _tracker.SocketOpened("a");
        _tracker.SetWantsToListen("a", true);
        _tracker.SocketClosed("a");
        Assert.Equal(0, _tracker.Count);
        Assert.Equal(["a"], _lost);
    }

    [Fact]
    public void Stopping_is_not_listening()
    {
        _tracker.SocketOpened("a");
        _tracker.SetWantsToListen("a", true);
        _tracker.SetWantsToListen("a", false);
        Assert.Equal([1, 0], _counts);
    }

    [Fact]
    public void Counts_every_client_once()
    {
        _tracker.SocketOpened("a");
        _tracker.SetWantsToListen("a", true);
        _tracker.StreamOpened("a");
        _tracker.StreamOpened("b");
        Assert.Equal(2, _tracker.Count);
    }

    [Fact]
    public void With_two_sockets_of_the_same_client_one_can_close()
    {
        _tracker.SocketOpened("a");
        _tracker.SetWantsToListen("a", true);
        _tracker.SocketOpened("a");
        _tracker.SocketClosed("a");
        Assert.Equal(1, _tracker.Count);
        Assert.Empty(_lost); // the streams belong to the one that is alive
    }
}
