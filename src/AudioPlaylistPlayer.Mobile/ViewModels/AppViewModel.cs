using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using AudioPlaylistPlayer.Core.Models;
using AudioPlaylistPlayer.Core.Playback;

namespace AudioPlaylistPlayer.Mobile.ViewModels;

public sealed class AppViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly PlayerController _player;
    private readonly MusicLibrary _library;
    private readonly PlaylistLibrary _playlistLibrary;
    private IDispatcherTimer? _uiTimer;

    public AppViewModel(PlayerController player, MusicLibrary library, PlaylistLibrary playlistLibrary)
    {
        _player = player;
        _library = library;
        _playlistLibrary = playlistLibrary;

        Playlists = new ObservableCollection<Playlist>();
        AllTracks = new ObservableCollection<Track>();

        RefreshPlaylists();
        RefreshAllTracks();

        PlayAllCommand = new Command(async () => await PlayAllAsync());

        // ИСПРАВЛЕНИЕ: раньше использовался Shell.Current.GoToAsync("AllTracksPage"),
        // но эти страницы не зарегистрированы как маршруты Shell — переход бросал
        // InvalidOperationException внутри async-lambda команды, и приложение падало.
        // Теперь используется прямой Navigation.PushAsync с созданием страниц через DI.
        NavigateToAllTracksCommand = new Command(async () => await NavigateAsync<AllTracksPage>("Не удалось открыть «Все треки»"));
        NavigateToPlaylistsCommand = new Command(async () => await NavigateAsync<PlaylistsPage>("Не удалось открыть «Плейлисты»"));

        CreatePlaylistCommand = new Command(async () => await CreatePlaylistAsync());
        AddTracksCommand = new Command(async () => await AddTracksAsync());
        PlayTrackCommand = new Command<Track?>(track => { if (track is not null) _ = PlayTrackAsync(track); });

        // Команды нижней панели «Сейчас играет»
        TogglePlayPauseCommand = new Command(async () => await TogglePlayPauseAsync());
        SkipBackCommand = new Command(async () => await GuardedAsync(() => _player.PreviousAsync()));
        SkipForwardCommand = new Command(async () => await GuardedAsync(() => _player.NextAsync(automatic: false)));

        // Обновление панели: по событию Changed + таймер 500 мс для позиции/прогресса
        _player.Changed += OnPlayerChanged;
        Dispatcher.Dispatch(() =>
        {
            _uiTimer = Dispatcher.CreateTimer();
            _uiTimer.Interval = TimeSpan.FromMilliseconds(500);
            _uiTimer.Tick += (_, _) => RefreshNowPlaying();
            _uiTimer.Start();
        });

        RefreshNowPlaying();
    }

    public ObservableCollection<Playlist> Playlists { get; }
    public ObservableCollection<Track> AllTracks { get; }

    public ICommand CreatePlaylistCommand { get; }
    public ICommand AddTracksCommand { get; }
    public ICommand PlayTrackCommand { get; }

    public ICommand NavigateToAllTracksCommand { get; }
    public ICommand NavigateToPlaylistsCommand { get; }
    public ICommand PlayAllCommand { get; }

    public ICommand TogglePlayPauseCommand { get; }
    public ICommand SkipBackCommand { get; }
    public ICommand SkipForwardCommand { get; }

    // ===== Панель «Сейчас играет» =====
    private string _nowPlayingTitle = "";
    private string _nowPlayingTime = "";
    private string _playPauseGlyph = "▶";
    private double _progressRatio;
    private bool _hasActiveTrack;

    public string NowPlayingTitle
    {
        get => _nowPlayingTitle;
        set { if (_nowPlayingTitle != value) { _nowPlayingTitle = value; OnPropertyChanged(); } }
    }

    public string NowPlayingTime
    {
        get => _nowPlayingTime;
        set { if (_nowPlayingTime != value) { _nowPlayingTime = value; OnPropertyChanged(); } }
    }

    public string PlayPauseGlyph
    {
        get => _playPauseGlyph;
        set { if (_playPauseGlyph != value) { _playPauseGlyph = value; OnPropertyChanged(); } }
    }

    public double ProgressRatio
    {
        get => _progressRatio;
        set { if (Math.Abs(_progressRatio - value) > 0.001) { _progressRatio = value; OnPropertyChanged(); } }
    }

    public bool HasActiveTrack
    {
        get => _hasActiveTrack;
        set { if (_hasActiveTrack != value) { _hasActiveTrack = value; OnPropertyChanged(); } }
    }

    private void OnPlayerChanged(object? sender, EventArgs e) => RefreshNowPlaying();

    private void RefreshNowPlaying()
    {
        var track = _player.CurrentTrack;
        HasActiveTrack = track is not null;
        if (track is null)
        {
            NowPlayingTitle = "";
            NowPlayingTime = "";
            ProgressRatio = 0;
            return;
        }

        NowPlayingTitle = track.Title;
        PlayPauseGlyph = _player.Status == PlaybackStatus.Playing ? "⏸" : "▶";

        var position = _player.PositionSeconds;
        var duration = _player.DurationSeconds ?? 0;
        NowPlayingTime = duration > 0
            ? $"{FormatTime(position)} / {FormatTime(duration)}"
            : FormatTime(position);
        ProgressRatio = duration > 0 ? Math.Clamp(position / duration, 0, 1) : 0;
    }

    private static string FormatTime(double seconds)
    {
        if (seconds < 0 || double.IsNaN(seconds) || double.IsInfinity(seconds))
            seconds = 0;
        var ts = TimeSpan.FromSeconds(seconds);
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}"
            : $"{ts.Minutes}:{ts.Seconds:00}";
    }

    private async Task TogglePlayPauseAsync()
    {
        try
        {
            if (_player.Status == PlaybackStatus.Playing)
            {
                _player.Pause();
            }
            else
            {
                await _player.PlayAsync();
            }
        }
        catch (Exception ex)
        {
            _player.Stop();
            var page = Application.Current?.Windows?.FirstOrDefault()?.Page;
            if (page is not null)
                await page.DisplayAlertAsync("Ошибка воспроизведения", ex.Message, "ОК");
        }
    }

    private static async Task GuardedAsync(Func<Task> action)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            var page = Application.Current?.Windows?.FirstOrDefault()?.Page;
            if (page is not null)
                await page.DisplayAlertAsync("Ошибка", ex.Message, "ОК");
        }
    }

    public void Dispose()
    {
        _player.Changed -= OnPlayerChanged;
        _uiTimer?.Stop();
    }

    private static INavigation CurrentNavigation =>
        Application.Current?.Windows?.FirstOrDefault()?.Page?.Navigation
        ?? throw new InvalidOperationException("Навигация недоступна.");

    private static Task NavigateAsync<TPage>(string errorTitle) where TPage : Page
    {
        try
        {
            var services = IPlatformApplication.Current?.Services;
            if (services is null)
                return Task.CompletedTask;

            // Страницы зарегистрированы в DI как transient — создаём через сервис-провайдер.
            var page = ActivatorUtilities.CreateInstance<TPage>(services);
            return CurrentNavigation.PushAsync(page);
        }
        catch (Exception ex)
        {
            var page = Application.Current?.Windows?.FirstOrDefault()?.Page;
            return page?.DisplayAlertAsync(errorTitle, ex.Message, "ОК") ?? Task.CompletedTask;
        }
    }

    private void RefreshPlaylists()
    {
        Playlists.Clear();
        foreach (var playlist in _playlistLibrary.Playlists)
        {
            Playlists.Add(playlist);
        }
    }

    private void RefreshAllTracks()
    {
        AllTracks.Clear();
        foreach (var track in _library.AllTracks)
        {
            AllTracks.Add(track);
        }
    }

    private async Task PlayAllAsync()
    {
        var page = Application.Current?.Windows?.FirstOrDefault()?.Page;
        if (page is null) return;

        if (_library.AllTracks.Count == 0)
        {
            await page.DisplayAlertAsync("Пусто", "Сначала добавьте аудиофайлы кнопкой «Добавить».", "ОК");
            return;
        }

        var allMusic = new Playlist("Вся музыка");
        foreach (var t in _library.AllTracks)
        {
            allMusic.AddTrackId(t.Id);
        }

        _player.SelectPlaylist(allMusic, 0);

        // ИСПРАВЛЕНИЕ КРАША: ошибки воспроизведения (отсутствующий/повреждённый файл,
        // нечитаемый формат) раньше уходили в необработанное исключение и приложение
        // вылетало. Теперь всё перехватывается и показывается пользователю.
        try
        {
            await _player.PlayAsync();
        }
        catch (Exception ex)
        {
            _player.Stop();
            await page.DisplayAlertAsync("Ошибка воспроизведения", ex.Message, "ОК");
            return;
        }

        // Переход на страницу очереди, где находится плеер
        await NavigateAsync<QueuePage>("Не удалось открыть очередь воспроизведения");
    }
    private async Task CreatePlaylistAsync()
    {
        var page = Application.Current?.Windows[0]?.Page;
        if (page == null) return;

        var name = await page.DisplayPromptAsync("Новый плейлист", "Введите название:", "Создать", "Отмена");
        if (!string.IsNullOrWhiteSpace(name))
        {
            try
            {
                _playlistLibrary.Create(name);
                RefreshPlaylists();
            }
            catch (InvalidOperationException ex)
            {
                await page.DisplayAlertAsync("Ошибка", ex.Message, "ОК");
            }
        }
    }

    private async Task AddTracksAsync()
    {
        var page = Application.Current?.Windows[0]?.Page;
        if (page == null) return;

        try
        {
            var customFileType = new FilePickerFileType(new Dictionary<DevicePlatform, IEnumerable<string>>
            {
                { DevicePlatform.iOS, new[] { "public.audio" } },
                { DevicePlatform.Android, new[] { "audio/*" } },
                { DevicePlatform.WinUI, new[] { ".mp3", ".wav", ".m4a", ".ogg", ".flac" } },
            });

            var results = await FilePicker.Default.PickMultipleAsync(new PickOptions
            {
                PickerTitle = "Выберите аудиофайлы",
                FileTypes = customFileType,
            });

            if (results == null || !results.Any()) return;

            foreach (var file in results)
            {
                var cachePath = Path.Combine(FileSystem.CacheDirectory, file.FileName);
                
                using (var sourceStream = await file.OpenReadAsync())
                using (var destStream = File.Create(cachePath))
                {
                    await sourceStream.CopyToAsync(destStream);
                }

                // Резервная копия в AppDataDirectory — кэш может быть очищён ОС,
                // и тогда воспроизведение падало бы с FileNotFoundException.
                var backupDir = Path.Combine(FileSystem.AppDataDirectory, "TrackBackup");
                Directory.CreateDirectory(backupDir);
                File.Copy(cachePath, Path.Combine(backupDir, file.FileName), overwrite: true);

                var track = new Track(file.FileName, new FileTrackSource(cachePath));
                _library.AddTrack(track);
            }
            
            RefreshAllTracks();
            await page.DisplayAlertAsync("Успех", $"Добавлено {results.Count()} треков", "ОК");
        }
        catch (Exception ex)
        {
            await page.DisplayAlertAsync("Ошибка", $"Не удалось добавить треки: {ex.Message}", "ОК");
        }
    }

    private async Task PlayTrackAsync(Track track)
    {
        var page = Application.Current?.Windows?.FirstOrDefault()?.Page;
        if (page is null) return;

        // Создаем временный плейлист из всех треков и запускаем нужный
        var allMusic = new Playlist("Все треки");
        foreach (var t in _library.AllTracks) allMusic.AddTrackId(t.Id);

        // Ищем индекс вручную, так как IReadOnlyList<Guid> не имеет метода IndexOf
        int index = -1;
        for (int i = 0; i < allMusic.TrackIds.Count; i++)
        {
            if (allMusic.TrackIds[i] == track.Id)
            {
                index = i;
                break;
            }
        }

        if (index < 0)
        {
            await page.DisplayAlertAsync("Ошибка", "Трек не найден в библиотеке.", "ОК");
            return;
        }

        _player.SelectPlaylist(allMusic, index);

        // ИСПРАВЛЕНИЕ КРАША: запуск воспроизведения защищён от ошибок —
        // вместо вылета приложения показываем сообщение.
        try
        {
            await _player.PlayAsync();
        }
        catch (Exception ex)
        {
            _player.Stop();
            await page.DisplayAlertAsync("Ошибка воспроизведения", ex.Message, "ОК");
            return;
        }

        await NavigateAsync<QueuePage>("Не удалось открыть очередь воспроизведения");
    }
    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}