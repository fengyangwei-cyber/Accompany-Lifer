using Youling.Application.Expressions;
using Youling.Application.Life;
using Youling.Desktop.Rendering;

namespace Youling.Desktop.Integration;

internal interface ICompanionPetWindow
{
    Func<PetCommand?>? ActiveMode { get; set; }
    Func<bool>? CommonStoryActive { get; set; }
    Func<VoiceSessionMode>? VoiceMode { get; set; }
    long MenuTarget { get; }
    double Left { get; set; }
    double Top { get; set; }
    event EventHandler? Closed;
    event Action? TalkRequested;
    event Action<string>? MessageSubmitted;
    event Action<PetCommand>? CommandRequested;
    event Action<CompanionActionPreset>? ActionRequested;
    event Action<bool>? InputVisibilityChanged;
    void Show();
    void Close();
    void SetCoat(int coat);
    void SetSpirit(SpiritAsset? asset);
    void ShowNote(string? note);
    void SetInput(string text);
    void SetInputVisible(bool visible);
    void SetSpeaking(bool value);
    void React(PetExpression face, PetMotionCue motion, bool freeze);
    void PlayAction(CompanionActionPreset preset, string? message = null);
}
