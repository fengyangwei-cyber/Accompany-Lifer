using System.IO;
using System.Windows;
using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop;

public partial class MainWindow
{
    private readonly ComputerOperator _computerOperator = new();

    private async Task RunComputerTaskAsync(string instruction, int current, bool live)
    {
        if (!_preferences.AllowComputerControl)
        {
            ShowReply(_preferences.Name,
                "电脑操作还没有开启。请到「伙伴设置」勾选“允许在每次确认后操作这台电脑”，之后每个具体任务仍会单独确认。");
            Pose(PetExpression.Caring, PetMotionCue.Observe);
            return;
        }
        var requestDecision = ComputerCommandPolicy.InspectRequest(instruction);
        if (!requestDecision.Allowed)
        {
            ShowReply(_preferences.Name, requestDecision.Reason + " 我不会执行，也不会假装完成。");
            Pose(PetExpression.Serious, PetMotionCue.SeriousSit);
            return;
        }
        var owner = _petProbe as Window ?? this;
        var confirmation = System.Windows.MessageBox.Show(owner,
            $"允许桌宠为这件事操作电脑吗？\n\n{instruction}\n\n" +
            "它可能启动应用、读写文件、访问网页或运行 PowerShell。格式化磁盘、批量删除、关闭安全防护、读取密钥/Cookie 和远程脚本直接执行会被本机拦截。",
            "确认本次电脑操作", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (confirmation != MessageBoxResult.OK || _closed || current != _turnId)
        {
            ShowReply(_preferences.Name, "好，这次没有操作你的电脑。", false);
            return;
        }

        using var stop = new CancellationTokenSource(TimeSpan.FromMinutes(4));
        _operation = stop;
        UpdateActions();
        ShowReply(_preferences.Name, "好，我在后台处理，会把真正执行和验证后的结果告诉你。", false);
        Pose(PetExpression.Focused, PetMotionCue.Settle);
        try
        {
            var result = await _computerOperator.RunAsync(instruction, message =>
            {
                if (_closed || current != _turnId) return;
                void Update()
                {
                    Feedback.Text = message;
                    _petProbe?.ShowNote(message);
                    _dismissAt = Environment.TickCount64 + 12000;
                }
                if (Dispatcher.CheckAccess()) Update();
                else _ = Dispatcher.InvokeAsync(Update);
            }, stop.Token);
            if (_closed || current != _turnId || stop.IsCancellationRequested) return;
            ShowReply(_preferences.Name, result.Message, result.Succeeded);
            Pose(result.Succeeded ? PetExpression.Happy : PetExpression.Caring,
                result.Succeeded ? PetMotionCue.Play : PetMotionCue.Breathe);
            if (result.Succeeded)
            {
                if ((live || _preferences.ReadAloud) && !Frozen && CloudSpeechReady)
                {
                    var spoken = result.Message.Length > 1000 ? result.Message[..1000] + "……" : result.Message;
                    var stream = BeginSpeechStream();
                    if (stream != null) CompleteSpeechStream(stream, spoken);
                }
                await RememberInteractionAsync(instruction, stop.Token, result.Message,
                    "和鲸鲸一起操作电脑", "computer-task");
            }
        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId)
                ShowReply("已停止", "电脑操作已经停止，没有继续执行后面的步骤。", false);
        }
        catch (DeepSeekTextException ex)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("电脑操作未完成",
                    ex.Code == "quota" ? LimitMessage() ?? ex.Message :
                    "操作引擎暂时没有得到可靠计划，已经停止，不会假装完成。", false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException
            or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            if (!_closed && current == _turnId)
            {
                ShowReply("电脑操作未完成", "本机执行器没有正常启动或中途退出，已经停止后续步骤。", false);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
            }
        }
        finally
        {
            if (_operation == stop)
            {
                _operation = null;
                if (!_closed) UpdateActions();
            }
        }
    }
}
