using Youling.Application.Expressions;
using Youling.Desktop.Rendering;

namespace Youling.Desktop.Integration;

internal interface ICompanionPetWindow
{
    double Left { get; set; }
    double Top { get; set; }
    event EventHandler? Closed;
    event Action? TalkRequested;
    void Show();
    void Close();
    void SetCoat(int coat);
    void SetSpirit(SpiritAsset? asset);
    void ShowNote(string? note);
    void SetSpeaking(bool value);
    void React(PetExpression face, PetMotionCue motion, bool freeze);
}
