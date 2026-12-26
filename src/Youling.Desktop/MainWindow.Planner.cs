using Youling.Application.Expressions;
using Youling.Desktop.Integration;
using Youling.Infrastructure.Windows.Cloud;

namespace Youling.Desktop;

public partial class MainWindow
{
    private async Task<bool> TryApplyPlannerAsync(string message, string previousUser,
        string previousAssistant, int current, bool live)
    {
        if (!CloudReady || !_intentPlanner.ShouldPlan(message)) return false;
        using var planning = new CancellationTokenSource(TimeSpan.FromSeconds(26));
        _operation = planning;
        UpdateActions();
        Pose(PetExpression.Curious, PetMotionCue.Observe);
        ShowReply(_preferences.Name, "我先确认一下你的意思…", false);
        CompanionActionPlan plan;
        try
        {
            var context = new CompanionPlanContext(previousUser, previousAssistant,
                _music.PlanningArtist, _music.PlanningTitle, _music.PlanningPending,
                _lastTaskKind?.ToString() ?? "", _guessSecret != 0,
                _plannerLastMode, _watch != null);
            plan = await _intentPlanner.PlanAsync(message, context, planning.Token);
        }
        catch (OperationCanceledException)
        {
            if (!_closed && current == _turnId && _operation == planning)
            {
                const string timeout = "这次没等到任务计划，还没有执行操作。可以再试一次。";
                ShowReply(_preferences.Name, timeout);
                Pose(PetExpression.Caring, PetMotionCue.Breathe);
                SpeakCompanionReply(timeout, live);
            }
            return true;
        }
        catch (DeepSeekTextException ex)
        {
            if (_closed || current != _turnId) return true;
            var honest = ex.Code == "quota" ? LimitMessage() ?? ex.Message :
                "我刚才没能确认清楚你的意思，所以没有执行任何操作。可以稍后再试一次。";
            ShowReply(_preferences.Name, honest, false);
            Pose(PetExpression.Caring, PetMotionCue.Breathe);
            return true;
        }
        finally
        {
            if (_operation == planning)
            {
                _operation = null;
                if (!_closed) UpdateActions();
            }
        }
        if (_closed || current != _turnId || planning.IsCancellationRequested) return true;
        _plannerLastMode = plan.Action == CompanionPlanAction.Chat ? "chat" :
            plan.Action is CompanionPlanAction.Clarify or CompanionPlanAction.Unsupported
                ? _plannerLastMode : "action";

        switch (plan.Action)
        {
            case CompanionPlanAction.Chat:
                return false;
            case CompanionPlanAction.Clarify:
            case CompanionPlanAction.Unsupported:
                ShowReply(_preferences.Name, plan.ReplyText);
                Pose(PetExpression.Caring, PetMotionCue.Observe);
                SpeakCompanionReply(plan.ReplyText, live);
                return true;
            case CompanionPlanAction.MusicPlay:
                StopLive();
                var playResult = await PlayMusicAsync(MusicRequest.NormalizePlanned(
                    plan.Query, plan.Mood, plan.Artist, plan.Queue?.ToArray()));
                if (!_closed && current == _turnId)
                {
                    ShowReply(_preferences.Name, playResult);
                    SpeakCompanionReply(playResult, live);
                }
                return true;
            case CompanionPlanAction.MusicNext:
            case CompanionPlanAction.MusicPause:
            case CompanionPlanAction.MusicResume:
            case CompanionPlanAction.MusicStatus:
                StopLive();
                var musicAction = plan.Action switch
                {
                    CompanionPlanAction.MusicNext => MusicAction.Next,
                    CompanionPlanAction.MusicPause => MusicAction.Pause,
                    CompanionPlanAction.MusicResume => MusicAction.Resume,
                    _ => MusicAction.Status
                };
                var controlResult = await PlayMusicAsync(new(musicAction));
                if (!_closed && current == _turnId)
                {
                    ShowReply(_preferences.Name, controlResult);
                    SpeakCompanionReply(controlResult, live);
                }
                return true;
            case CompanionPlanAction.Write:
            case CompanionPlanAction.EditDocument:
            case CompanionPlanAction.Recommend:
                StopLive();
                var kind = plan.Action switch
                {
                    CompanionPlanAction.Write => ConversationTaskKind.Writing,
                    CompanionPlanAction.EditDocument => ConversationTaskKind.Document,
                    _ => ConversationTaskKind.Recommendation
                };
                await RunConversationTaskAsync(
                    plan.Instruction.Length > 0 ? plan.Instruction : message, kind, current, live);
                return true;
            case CompanionPlanAction.CreateDocument:
                StopLive();
                await RunCreateDocumentAsync(plan, message, current, live);
                return true;
            case CompanionPlanAction.MonitorTask:
                StopLive();
                await RunMonitorTaskAsync(plan, message, current, live);
                return true;
            case CompanionPlanAction.ComputerTask:
                StopLive();
                await RunComputerTaskAsync(
                    plan.Instruction.Length > 0 ? plan.Instruction : message, current, live);
                return true;
            case CompanionPlanAction.GameStart:
                return await TryRespondGame("陪我玩猜数字", current, live);
            case CompanionPlanAction.GameGuess:
                return await TryRespondGame(plan.Query, current, live);
            case CompanionPlanAction.GameStop:
                return await TryRespondGame("不玩了", current, live);
            default:
                return false;
        }
    }
}
