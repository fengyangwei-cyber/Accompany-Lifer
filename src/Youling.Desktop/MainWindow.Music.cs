using System.IO;
using System.Net.Http;
using System.Text.Json;
using Youling.Application.Life;
using Youling.Desktop.Integration;
using Windows.Media.Control;

namespace Youling.Desktop;

public partial class MainWindow
{
    private readonly CompanionMusic _music = new();
    private CancellationTokenSource? _musicStop;
    private CancellationTokenSource? _musicSupervise;
    private bool _watchMusic;
    private bool _checkingMusic;
    private bool _musicBusy;
    private int _musicSerial;
    private long _nextMusicCheck;
    private readonly CompanionGreetingRotator _musicGreetings = new();
    private ICompanionPetWindow? _musicActionSurface;

    private void MusicFeedback(string text)
    {
        if (_closed) return;
        Feedback.Text = text;
        _petProbe?.ShowNote(text);
        _dismissAt = Environment.TickCount64 + 9000;
    }

    private async Task<string> PlayMusicAsync(MusicRequest request)
    {
        if (_paused && request.Action is not (MusicAction.Pause or MusicAction.Status))
            return "先结束暂停，再一起听歌吧。";
        _musicStop?.Cancel();
        _musicSupervise?.Cancel();
        var serial = ++_musicSerial;
        _musicBusy = true;
        using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(28));
        _musicStop = stop;
        string answer;
        try
        {
            answer = await _music.ExecuteAsync(request, t =>
            {
                if (!stop.IsCancellationRequested) MusicFeedback(t);
            }, stop.Token);
        }
        catch (OperationCanceledException) { answer = "点播等待已结束。"; }
        catch (FileNotFoundException) { answer = "没有找到 QQ 音乐客户端。"; }
        catch (Exception ex) when (ex is HttpRequestException or IOException or InvalidOperationException
            or KeyNotFoundException or FormatException or JsonException or System.Runtime.InteropServices.COMException
            or System.ComponentModel.Win32Exception or UnauthorizedAccessException or ArgumentException)
        { answer = "暂时没能确认播放，请检查 QQ 音乐连接或歌曲权限。"; }
        finally
        {
            if (serial == _musicSerial) _musicBusy = false;
        }
        if (_musicStop == stop && !_closed)
        {
            _musicStop = null;
            MusicFeedback(answer);
            _ = RememberSharedMomentAsync("和鲸鲸一起听歌", "音乐操作的实际反馈：" + answer, "music");
            _watchMusic = true;
            _nextMusicCheck = 0;
            CheckMusic();
        }
        return answer;
    }

    private async void CheckMusic()
    {
        if (!_watchMusic || _checkingMusic || _musicBusy || _closed || Environment.TickCount64 < _nextMusicCheck) return;
        _checkingMusic = true;
        _nextMusicCheck = Environment.TickCount64 + 1500;
        try
        {
            using var supervise = new CancellationTokenSource(TimeSpan.FromSeconds(35));
            _musicSupervise = supervise;
            var continuation = await _music.SuperviseAsync(supervise.Token);
            if (!string.IsNullOrEmpty(continuation) && !_closed)
            {
                MusicFeedback(continuation);
                _watchMusic = true;
                _nextMusicCheck = Environment.TickCount64 + 1500;
            }
            var manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = CompanionMusic.Find(manager);
            if (session == null) _watchMusic = false;
            SetMusicMotion(session?.GetPlaybackInfo()?.PlaybackStatus ==
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing);
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is System.Runtime.InteropServices.COMException or UnauthorizedAccessException or InvalidOperationException)
        { SetMusicMotion(false); }
        finally
        {
            _musicSupervise = null;
            _checkingMusic = false;
        }
    }

    private void SetMusicMotion(bool playing)
    {
        if (_closed) return;
        var dance = playing && !Frozen;
        if (_portrait != null) _portrait.MusicPlaying = dance;
        if (_petProbe is PetWindow pet) pet.MusicPlaying = dance;
        if (!dance)
        {
            _musicActionSurface = null;
            return;
        }
        if (_petProbe == null || ReferenceEquals(_musicActionSurface, _petProbe)) return;

        // 同一次播放只在小剧场问候一次；暂停后重播或换到新桌宠实例时可以再次触发。
        var greeting = _musicGreetings.Next(CompanionGreetingKind.MusicPlaying, DateTimeOffset.Now);
        var action = CompanionActionRules.ForGreetingPreset(CompanionGreetingKind.MusicPlaying);
        PlayCompanionAction(action, greeting.Text);
        _musicActionSurface = _petProbe;
        _dismissAt = Environment.TickCount64 + 18000;
    }
}
