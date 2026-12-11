namespace AudioPlaylistPlayer.Mobile;

public partial class QueuePage : ContentPage
{
    // ИСПРАВЛЕНИЕ: страница создаётся через DI (ActivatorUtilities в AppViewModel),
    // но BindingContext не выставлялся — все привязки на странице были пусты.
    public QueuePage(ViewModels.AppViewModel vm)
    {
        InitializeComponent();
        BindingContext = vm;
    }
}