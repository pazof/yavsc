using System.Threading.Tasks;

namespace PostIt.ViewModels.Chat;

public class CallPageViewModel(ChatViewModel chat) : ViewModelBase
{
    public virtual string Header => "Appel audio-video";
    public virtual bool IsAudioPage => false;
    public bool ShowLanCalls => Chat.SupportsLanCalls &&
        Chat.VideoCall?.IsGroupCall != true &&
        Chat.VideoCall?.Targets.Length is null or <= 1 &&
        (!IsAudioPage || Chat.LanCall?.SupportsAudioOnly == true);
    public virtual string Description =>
        Chat.VideoCall?.IsGroupCall == true || Chat.VideoCall?.Targets.Length > 1
        ? "Appel de groupe : tous les participants doivent etre presents dans le meme salon. Quitter cette page termine l'appel."
        : "Choisissez WebRTC ou SRTP direct. Les deux participants doivent etre presents dans le meme salon. Quitter cette page termine l'appel.";
    public ChatViewModel Chat { get; } = chat;
    public override bool CanNavigateNext { get; protected set; } = false;
    public override bool CanNavigatePrevious { get; protected set; } = true;

    public Task HangupAsync() => Chat.HangupCallsAsync();
}
