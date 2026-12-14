using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using LE.SaveEditor.Presentation.Services;
using LE.SaveEditor.Presentation.Services.Toasts;
using LE.SaveEditor.Presentation.ViewModels.Notifications;
using LE.SaveEditor.Presentation.ViewModels.Shell;
using LE.SaveEditor.Services.Desktop;
using LE.SaveEditor.Services.Notifications;
using LE.SaveEditor.Services.Saves;
using LE.SaveEditor.Services.Settings;

namespace LE.SaveEditor.Tests.Presentation;

/// <summary>The Linux-only "Create desktop entry" title bar button.</summary>
public sealed class CreateDesktopEntryCommandTests
{
    [Fact]
    public void Unsupported_HidesAndDisablesTheButton()
    {
        var viewModel = Create(new FakeDesktopEntryService { IsSupported = false }, new RecordingToastService());

        Assert.False(viewModel.CanCreateDesktopEntry);
        Assert.False(viewModel.CreateDesktopEntryCommand.CanExecute(null));
    }

    [Fact]
    public async Task Success_CreatesTheEntry_AndShowsWhereItIs()
    {
        var service = new FakeDesktopEntryService { Result = "/home/me/.local/share/applications/le-save-editor.desktop" };
        var toasts = new RecordingToastService();
        var viewModel = Create(service, toasts);

        Assert.True(viewModel.CreateDesktopEntryCommand.CanExecute(null));
        await viewModel.CreateDesktopEntryCommand.ExecuteAsync(null);

        Assert.Equal(1, service.Calls);
        var (message, severity) = Assert.Single(toasts.Shown);
        Assert.Equal(NotificationSeverity.Success, severity);
        Assert.Contains(service.Result, message);
    }

    [Fact]
    public async Task Failure_ShowsAnErrorToast_InsteadOfThrowing()
    {
        var service = new FakeDesktopEntryService { Error = new UnauthorizedAccessException("Access denied") };
        var toasts = new RecordingToastService();
        var viewModel = Create(service, toasts);

        await viewModel.CreateDesktopEntryCommand.ExecuteAsync(null);

        var (message, severity) = Assert.Single(toasts.Shown);
        Assert.Equal(NotificationSeverity.Error, severity);
        Assert.Contains("Access denied", message);
    }

    private static MainViewModel Create(IDesktopEntryService desktopEntryService, IToastService toastService) =>
        new(
            Unused.Of<IDialogService>(),
            Unused.Of<ISettingsService>(),
            Unused.Of<ISaveFolderLoader>(),
            Unused.Of<ICharacterSaveWriter>(),
            Unused.Of<IStashSaveWriter>(),
            new EmptyNotificationService(),
            new NoIconProvider(),
            new EmptyItemBaseCatalog(),
            toastService,
            desktopEntryService,
            new NotificationCenterViewModel(new EmptyNotificationService()));

    private sealed class FakeDesktopEntryService : IDesktopEntryService
    {
        public bool IsSupported { get; init; } = true;
        public string Result { get; init; } = "/tmp/le-save-editor.desktop";
        public Exception? Error { get; init; }
        public int Calls { get; private set; }

        public Task<string> CreateAsync(CancellationToken cancellationToken = default)
        {
            Calls++;
            return Error is null ? Task.FromResult(Result) : Task.FromException<string>(Error);
        }
    }

    private sealed class RecordingToastService : IToastService
    {
        public List<(string Message, NotificationSeverity Severity)> Shown { get; } = [];

        public ReadOnlyObservableCollection<Toast> Toasts { get; } = new([]);

        public IRelayCommand<Toast> DismissCommand { get; } = new RelayCommand<Toast>(_ => { });

        public Toast Show(string message, NotificationSeverity severity = NotificationSeverity.Info, TimeSpan? duration = null)
        {
            Shown.Add((message, severity));
            return null!;
        }

        public Toast ShowPersistent(string message, NotificationSeverity severity = NotificationSeverity.Info, bool isClosable = false) =>
            throw new InvalidOperationException("Not expected.");

        public void Dismiss(Toast toast)
        {
        }
    }

    private sealed class EmptyNotificationService : INotificationService
    {
        public ReadOnlyObservableCollection<Notification> Notifications { get; } = new([]);
        public int UnreadCount => 0;
        public event EventHandler? UnreadCountChanged { add { } remove { } }
        public void Notify(string title, string? message = null, NotificationSeverity severity = NotificationSeverity.Info) { }
        public void MarkAsRead(Notification notification) { }
        public void MarkAllAsRead() { }
        public void Remove(Notification notification) { }
        public void Clear() { }
    }
}
