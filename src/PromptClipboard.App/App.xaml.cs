using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Hardcodet.Wpf.TaskbarNotification;
using Microsoft.Extensions.DependencyInjection;
using PromptClipboard.App.Handlers;
using PromptClipboard.App.Helpers;
using PromptClipboard.App.Interfaces;
using PromptClipboard.App.ViewModels;
using PromptClipboard.App.Views;
using PromptClipboard.Application.Services;
using PromptClipboard.Application.UseCases;
using PromptClipboard.Domain.Entities;
using PromptClipboard.Domain.Interfaces;
using PromptClipboard.Infrastructure.Persistence;
using PromptClipboard.Infrastructure.Platform;
using Serilog;

namespace PromptClipboard.App;

public partial class App : System.Windows.Application
{
    private ServiceProvider? _services;
    private TaskbarIcon? _trayIcon;
    private PaletteWindow? _paletteWindow;
    private Win32HotkeyService? _hotkeyService;
    private ILogger? _log;
    private Mutex? _singleInstanceMutex;
    private bool _ownsMutex;
    private System.Windows.Controls.MenuItem? _updateMenuItem;

    private EventWaitHandle? _showRequest;
    private string? _activeHotkey;

    /// <summary>Another data folder, for tests. Such an instance runs next to the normal one.</summary>
    private static readonly string? DataDirOverride = Environment.GetEnvironmentVariable("PROMPTCLIPBOARD_DATA_DIR") is { Length: > 0 } dir
        ? Path.GetFullPath(dir)
        : null;

    private static readonly string AppDataPath = DataDirOverride ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "PromptClipboard");

    private static readonly string InstanceName = "PromptClipboard_SingleInstance" + (DataDirOverride == null
        ? string.Empty
        : "_" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DataDirOverride.ToUpperInvariant())))[..16]);

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Global exception handlers — must be first
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // Single instance check
        _singleInstanceMutex = new Mutex(true, "Global\\" + InstanceName, out var isNew);
        _ownsMutex = isNew;
        if (!isNew)
        {
            if (!TryShowRunningInstance())
                MessageBox.Show("Prompt Clipboard is already running.", "Prompt Clipboard", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        ListenForSecondLaunch();

        Directory.CreateDirectory(AppDataPath);

        // Logging
        var logPath = Path.Combine(AppDataPath, "logs", "promptclipboard-.log");
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.File(logPath, rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7,
                flushToDiskInterval: TimeSpan.FromSeconds(1))
            .CreateLogger();
        _log = Log.Logger;
        _log.Information("=== Prompt Clipboard starting ===");

        try
        {
            // DI
            var services = new ServiceCollection();
            ConfigureServices(services);
            _services = services.BuildServiceProvider();

            // Database
            var migrationRunner = _services.GetRequiredService<MigrationRunner>();
            try
            {
                migrationRunner.RunAll();
            }
            catch (BackupFailedException ex)
            {
                _log.Fatal(ex, "Database migration blocked — backup failed");
                var errorHandler = _services.GetRequiredService<IStartupErrorHandler>();
                errorHandler.HandleFatalError(
                    "Prompt Clipboard — Startup Error",
                    $"Database upgrade requires a backup, but backup failed:\n{ex.InnerException?.Message}\n\n" +
                    "Please check disk space/permissions and restart the application.",
                    ex);
                return;
            }
            catch (IncompatibleSchemaException ex)
            {
                _log.Fatal(ex, "Database migration blocked — incompatible schema");
                var errorHandler = _services.GetRequiredService<IStartupErrorHandler>();
                errorHandler.HandleFatalError(
                    "Prompt Clipboard — Startup Error",
                    $"Database schema is incompatible with this version:\n{ex.Message}\n\n" +
                    "Please restore from backup or run manual migration.",
                    ex);
                return;
            }

            // Seed data
            await PromptSeeder.SeedIfNeededAsync(
                _services.GetRequiredService<IPromptRepository>(),
                _services.GetRequiredService<ISettingsService>(),
                _log);

            // Analytics cleanup (runs if enabled)
            var currentSettings = _services.GetRequiredService<ISettingsService>().Load();
            if (currentSettings.EnableUsageStats)
            {
                try
                {
                    var analytics = _services.GetRequiredService<IAnalyticsService>();
                    await analytics.CleanupAsync(currentSettings.StatsRetentionDays, currentSettings.StatsMaxRows);
                }
                catch (Exception ex)
                {
                    _log.Warning(ex, "Analytics cleanup failed (non-fatal)");
                }
            }

            // Palette window
            _paletteWindow = new PaletteWindow();
            RestorePaletteSize(currentSettings);
            _paletteWindow.IsVisibleChanged += (_, _) =>
            {
                if (!_paletteWindow.IsVisible) SavePaletteSize();
            };

            var paletteVm = _services.GetRequiredService<PaletteViewModel>();
            _paletteWindow.DataContext = paletteVm;

            // Wire QuickAdd sub-VM
            var quickAdd = new QuickAddViewModel(
                _services.GetRequiredService<IPromptRepository>(),
                _services.GetRequiredService<ITagSuggestionRepository>(),
                _services.GetRequiredService<IDuplicateDetectionRepository>(),
                Log.Logger);
            paletteVm.InitializeQuickAdd(quickAdd);

            // Wire events
            paletteVm.PasteRequested += OnPasteRequested;
            paletteVm.PasteAsTextRequested += OnPasteAsTextRequested;
            paletteVm.EditRequested += OnEditRequested;
            paletteVm.CreateRequested += OnCreateRequested;
            paletteVm.CreateWithTitleRequested += OnCreateWithTitleRequested;
            paletteVm.CloseRequested += () =>
            {
                _log?.Debug("CloseRequested fired");
                _paletteWindow.HideWindow();
            };
            paletteVm.CopyRequested += OnCopyRequested;
            paletteVm.CopyRawRequested += OnCopyRawRequested;
            paletteVm.CopyTextRequested += OnCopyTextRequested;
            paletteVm.DuplicateRequested += OnDuplicateRequested;
            paletteVm.PinToggleRequested += OnPinToggleRequested;
            paletteVm.DeleteRequested += OnDeleteRequested;
            paletteVm.UndoDeleteRequested += OnUndoDeleteRequested;
            paletteVm.SettingsRequested += ShowSettings;
            paletteVm.UpdateRequested += () =>
            {
                var svc = _services!.GetRequiredService<IUpdateService>();
                svc.ApplyAndRestart();
            };

            // Hotkey
            _hotkeyService = _services.GetRequiredService<Win32HotkeyService>();
            var hotkeyHwndSource = new HwndSource(new HwndSourceParameters("PromptClipboardHotkeyWindow")
            {
                Width = 0,
                Height = 0,
                PositionX = -100,
                PositionY = -100,
                WindowStyle = 0
            });
            _hotkeyService.Initialize(hotkeyHwndSource);
            _hotkeyService.HotkeyPressed += OnHotkeyPressed;

            var settings = _services.GetRequiredService<ISettingsService>().Load();
            var wantedHotkey = HotkeyText.Format(settings.HotkeyModifiers, settings.HotkeyVk);
            if (_hotkeyService.Register(settings.HotkeyModifiers, settings.HotkeyVk))
            {
                _activeHotkey = wantedHotkey;
            }
            else
            {
                _log.Warning("Primary hotkey {Hotkey} failed, trying fallback Ctrl+Shift+Q", settings.Hotkey);
                const uint MOD_CTRL_SHIFT = 0x0002 | 0x0004;
                if (_hotkeyService.Register(MOD_CTRL_SHIFT, 0x51))
                    _activeHotkey = HotkeyText.Format(MOD_CTRL_SHIFT, 0x51);
                else
                    _log.Warning("Fallback hotkey also failed");
            }

            // Autostart: apply the setting when it was made in settings.json
            var autoStart = _services.GetRequiredService<IAutoStartService>();
            if (settings.AutoStart && !autoStart.IsEnabled)
                TrySetAutoStart(true);

            // Tray icon
            SetupTrayIcon();
            if (_activeHotkey != wantedHotkey)
            {
                _trayIcon!.ShowBalloonTip("Prompt Clipboard",
                    $"{wantedHotkey} is used by another app. "
                    + (_activeHotkey != null ? $"{_activeHotkey} opens the palette instead." : "Choose another hotkey in Settings."),
                    BalloonIcon.Warning);
            }

            // Auto-update: check if a previously downloaded update is pending
            var updateService = _services.GetRequiredService<IUpdateService>();
            if (updateService.IsUpdateReady)
            {
                ShowUpdateMenuItem(updateService.PendingVersion);
                paletteVm.UpdateVersion = updateService.PendingVersion;
            }

            // Background update check after 5s delay
            _ = Task.Run(async () =>
            {
                await Task.Delay(TimeSpan.FromSeconds(5));
                await CheckForUpdatesAsync();
            });

            _log.Information("=== Prompt Clipboard started successfully ===");
        }
        catch (Exception ex)
        {
            _log?.Fatal(ex, "Fatal error during startup");
            Log.CloseAndFlush();
            throw;
        }
    }

    // ── Second launch ──────────────────────────────────────────────────

    /// <summary>Asks the instance that is already running to open its palette.</summary>
    private static bool TryShowRunningInstance()
    {
        if (!EventWaitHandle.TryOpenExisting("Local\\" + InstanceName + "_Show", out var request)) return false;

        using (request)
        {
            // Windows lets only the app the user just started take the foreground; pass that on
            ForegroundPermission.GrantToAll();
            return request.Set();
        }
    }

    private void ListenForSecondLaunch()
    {
        _showRequest = new EventWaitHandle(false, EventResetMode.AutoReset, "Local\\" + InstanceName + "_Show");
        ThreadPool.RegisterWaitForSingleObject(_showRequest,
            (_, _) => Dispatcher.BeginInvoke(ShowPaletteFromTray), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    // ── Global Exception Handlers ──────────────────────────────────────

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _log?.Error(e.Exception, "[CRASH] DispatcherUnhandledException: {Message}", e.Exception.Message);
        Log.CloseAndFlush();
        // Don't swallow — let the app crash so user sees it, but we have the log
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception ex)
            _log?.Error(ex, "[CRASH] AppDomain.UnhandledException (terminating={Terminating}): {Message}",
                e.IsTerminating, ex.Message);
        else
            _log?.Error("[CRASH] AppDomain.UnhandledException (terminating={Terminating}): {Obj}",
                e.IsTerminating, e.ExceptionObject);
        Log.CloseAndFlush();
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _log?.Error(e.Exception, "[CRASH] UnobservedTaskException: {Message}", e.Exception?.Message);
        Log.CloseAndFlush();
        // Observe it so it doesn't kill the process
        e.SetObserved();
    }

    // ── Services ───────────────────────────────────────────────────────

    private void ConfigureServices(ServiceCollection services)
    {
        var settings = new SettingsService(AppDataPath, Log.Logger);
        var appSettings = settings.Load();

        var dbPath = string.IsNullOrEmpty(appSettings.DbPath)
            ? Path.Combine(AppDataPath, "prompts.db")
            : appSettings.DbPath;

        var connectionFactory = new SqliteConnectionFactory(dbPath);

        services.AddSingleton<ILogger>(Log.Logger);
        services.AddSingleton<ISettingsService>(settings);
        services.AddSingleton(connectionFactory);
        services.AddSingleton(new MigrationRunner(connectionFactory, Log.Logger));
        services.AddSingleton<SqlitePromptRepository>();
        services.AddSingleton<IPromptRepository>(sp => sp.GetRequiredService<SqlitePromptRepository>());
        services.AddSingleton<IAdvancedSearchRepository>(sp => sp.GetRequiredService<SqlitePromptRepository>());
        services.AddSingleton<ITagSuggestionRepository>(sp => sp.GetRequiredService<SqlitePromptRepository>());
        services.AddSingleton<IDuplicateDetectionRepository>(sp => sp.GetRequiredService<SqlitePromptRepository>());
        services.AddSingleton<SearchRankingService>();
        services.AddSingleton<TemplateEngine>();
        services.AddSingleton<ImportExportUseCase>();
        services.AddSingleton<Win32HotkeyService>();
        services.AddSingleton<IFocusTracker, FocusTracker>();
        services.AddSingleton<IFocusRestoreService, FocusRestoreService>();
        services.AddSingleton<IInputSimulator, Win32InputSimulator>();
        services.AddSingleton<IClipboardService, Win32ClipboardService>();
        services.AddSingleton<IWindowPositioner, Win32WindowPositioner>();
        services.AddSingleton<IntegrityLevelChecker>();
        services.AddSingleton<IUpdateService, VelopackUpdateService>();
        services.AddSingleton<IAutoStartService>(new RegistryAutoStartService(Environment.ProcessPath!));
        services.AddSingleton<PastePromptUseCase>();
        services.AddSingleton<IStartupErrorHandler, StartupErrorHandler>();
        services.AddSingleton<IAnalyticsService>(new SqliteAnalyticsService(AppDataPath, Log.Logger));
        services.AddSingleton<PaletteViewModel>();
    }

    // ── Tray ───────────────────────────────────────────────────────────

    private void SetupTrayIcon()
    {
        var iconUri = new Uri("pack://application:,,,/Resources/app.ico", UriKind.Absolute);
        var iconStream = System.Windows.Application.GetResourceStream(iconUri)?.Stream;

        _trayIcon = new TaskbarIcon();
        UpdateTrayToolTip();

        if (iconStream != null)
        {
            _trayIcon.Icon = new System.Drawing.Icon(iconStream);
        }

        var contextMenu = new System.Windows.Controls.ContextMenu();

        var showItem = new System.Windows.Controls.MenuItem { Header = "Show palette" };
        showItem.Click += (_, _) => ShowPaletteFromTray();
        contextMenu.Items.Add(showItem);

        var settingsItem = new System.Windows.Controls.MenuItem { Header = "Settings" };
        settingsItem.Click += (_, _) => ShowSettings();
        contextMenu.Items.Add(settingsItem);

        var autoStartItem = new System.Windows.Controls.MenuItem { Header = "Start with Windows" };
        autoStartItem.Click += (_, _) => TrySetAutoStart(!autoStartItem.IsChecked);
        contextMenu.Items.Add(autoStartItem);
        contextMenu.Opened += (_, _) =>
            autoStartItem.IsChecked = _services!.GetRequiredService<IAutoStartService>().IsEnabled;

        contextMenu.Items.Add(new System.Windows.Controls.Separator());

        var exitItem = new System.Windows.Controls.MenuItem { Header = "Exit" };
        exitItem.Click += (_, _) => ExitApplication();
        contextMenu.Items.Add(exitItem);

        _trayIcon.ContextMenu = contextMenu;
        _trayIcon.TrayMouseDoubleClick += (_, _) => ShowPaletteFromTray();
    }

    private void UpdateTrayToolTip()
        => _trayIcon!.ToolTipText = _activeHotkey == null ? "Prompt Clipboard" : $"Prompt Clipboard — {_activeHotkey}";

    private void SetAutoStart(bool enabled)
    {
        _services!.GetRequiredService<IAutoStartService>().SetEnabled(enabled);
        UpdateSettings(s => s.AutoStart = enabled);
    }

    private void TrySetAutoStart(bool enabled)
    {
        try
        {
            SetAutoStart(enabled);
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "Changing autostart to {Enabled} failed", enabled);
            _trayIcon?.ShowBalloonTip("Prompt Clipboard", "Couldn't change the startup setting", BalloonIcon.Error);
        }
    }

    // ── Settings ───────────────────────────────────────────────────────

    private async void ShowSettings()
    {
        if (_services == null || _paletteWindow == null || _paletteWindow.IsDialogOpen) return;

        try
        {
            var vm = new SettingsViewModel(
                _activeHotkey ?? "None",
                _services.GetRequiredService<IAutoStartService>().IsEnabled,
                _services.GetRequiredService<ImportExportUseCase>(),
                TryChangeHotkey,
                SetAutoStart,
                Log.Logger);
            var window = new SettingsWindow(vm);
            if (_paletteWindow.IsVisible)
            {
                window.Owner = _paletteWindow;
                window.WindowStartupLocation = WindowStartupLocation.CenterOwner;
            }

            _paletteWindow.SuppressDeactivate(true);
            try
            {
                window.ShowDialog();
            }
            finally
            {
                _paletteWindow.SuppressDeactivate(false);
            }

            if (_paletteWindow.IsVisible)
            {
                await _paletteWindow.ViewModel.ReloadAsync(); // there may be imported prompts
                _paletteWindow.Activate();
            }
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "Settings failed");
        }
    }

    private bool TryChangeHotkey(uint modifiers, uint vk)
    {
        if (!_hotkeyService!.Register(modifiers, vk)) return false;

        _activeHotkey = HotkeyText.Format(modifiers, vk);
        UpdateSettings(s => (s.HotkeyModifiers, s.HotkeyVk, s.Hotkey) = (modifiers, vk, _activeHotkey));
        UpdateTrayToolTip();
        return true;
    }

    /// <summary>Changes one setting on top of what is saved now. Call it on the UI thread.</summary>
    private void UpdateSettings(Action<AppSettings> change)
    {
        var service = _services!.GetRequiredService<ISettingsService>();
        var settings = service.Load();
        change(settings);
        service.Save(settings);
    }

    private void RestorePaletteSize(AppSettings settings)
    {
        if (settings.PaletteWidth <= 0 || settings.PaletteHeight <= 0) return;

        var screen = SystemParameters.WorkArea;
        _paletteWindow!.Width = Math.Clamp(settings.PaletteWidth, _paletteWindow.MinWidth, Math.Max(_paletteWindow.MinWidth, screen.Width));
        _paletteWindow.Height = Math.Clamp(settings.PaletteHeight, _paletteWindow.MinHeight, Math.Max(_paletteWindow.MinHeight, screen.Height));
        _savedPaletteSize = new Size(_paletteWindow.Width, _paletteWindow.Height);
    }

    private Size? _savedPaletteSize;

    private void SavePaletteSize()
    {
        if (_paletteWindow is not { WindowState: WindowState.Normal } window) return;

        var size = new Size(Math.Round(window.Width), Math.Round(window.Height));
        // The default size is not saved, so a later version can change it
        _savedPaletteSize ??= window.DefaultSize;
        if (size == _savedPaletteSize) return;

        _savedPaletteSize = size;
        UpdateSettings(s => (s.PaletteWidth, s.PaletteHeight) = (size.Width, size.Height));
    }

    // ── Show/Hide Palette ──────────────────────────────────────────────

    private void ShowPaletteFromTray()
    {
        if (_paletteWindow == null || _paletteWindow.IsDialogOpen) return;
        _log?.Debug("ShowPaletteFromTray");
        var focusTracker = _services!.GetRequiredService<IFocusTracker>();
        focusTracker.ClearSavedHwnd();
        if (!_paletteWindow.IsVisible)
        {
            var pos = _services!.GetRequiredService<IWindowPositioner>().GetCenteredPosition(_paletteWindow.Width, _paletteWindow.Height);
            _paletteWindow.Left = pos.X;
            _paletteWindow.Top = pos.Y;
        }
        ShowPalette();
    }

    private void OnHotkeyPressed()
    {
        _log?.Debug("OnHotkeyPressed, visible={Visible}", _paletteWindow?.IsVisible);
        // Hiding the palette would hide its open dialog too, with the text typed there
        if (_paletteWindow == null || _paletteWindow.IsDialogOpen) return;

        if (_paletteWindow.IsVisible)
        {
            _paletteWindow.HideWindow();
            return;
        }

        var focusTracker = _services!.GetRequiredService<IFocusTracker>();
        focusTracker.CaptureForegroundWindow();
        _log?.Debug("Captured target HWND: {Hwnd}", focusTracker.SavedHwnd);

        var positioner = _services!.GetRequiredService<IWindowPositioner>();
        var pos = positioner.GetPositionNearCaret(focusTracker.SavedHwnd, _paletteWindow.Width, _paletteWindow.Height);
        _paletteWindow.Left = pos.X;
        _paletteWindow.Top = pos.Y;
        _log?.Debug("Palette position: {X},{Y}", pos.X, pos.Y);

        ShowPalette();
    }

    private bool _isShowingPalette;

    private async void ShowPalette()
    {
        if (_paletteWindow == null) return;
        if (_isShowingPalette) return;
        _isShowingPalette = true;
        try
        {
            var focusTracker = _services!.GetRequiredService<IFocusTracker>();
            _paletteWindow.ViewModel.HasTarget = focusTracker.SavedHwnd != IntPtr.Zero;
            _log?.Debug("ShowPalette: hasTarget={HasTarget}", _paletteWindow.ViewModel.HasTarget);

            // Data first, so the window does not open with the old list or a wrong empty state.
            // A failed load shows its error in the palette.
            await _paletteWindow.ViewModel.ReloadAsync();
            _paletteWindow.ShowAndFocus();
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "ShowPalette failed");
        }
        finally
        {
            _isShowingPalette = false;
        }
    }

    // ── Edit / Create ──────────────────────────────────────────────────

    private async void OnEditRequested(Prompt prompt)
        => await ShowEditorAsync(vm => vm.LoadForEdit(prompt));

    private async void OnDuplicateRequested(Prompt prompt)
        => await ShowEditorAsync(vm => vm.LoadForDuplicate(prompt));

    private async void OnCreateRequested()
        => await ShowEditorAsync(vm => vm.LoadForCreate());

    private async void OnCreateWithTitleRequested(string title, string? tag, string? lang)
        => await ShowEditorAsync(vm => vm.LoadForCreate(title, tag, lang));

    private async Task ShowEditorAsync(Action<EditorViewModel> load)
    {
        if (_services == null || _paletteWindow == null) return;

        try
        {
            var vm = new EditorViewModel(
                _services.GetRequiredService<IPromptRepository>(),
                _services.GetRequiredService<ITagSuggestionRepository>(),
                Log.Logger);
            load(vm);
            _log?.Debug("Editor opened: {Title}", vm.WindowTitle);

            _paletteWindow.SuppressDeactivate(true);
            try
            {
                var editor = new EditorWindow { Owner = _paletteWindow };
                editor.Initialize(vm);
                editor.ShowDialog();
            }
            finally
            {
                _paletteWindow.SuppressDeactivate(false);
            }

            if (vm.CreatedPromptId is { } id)
                await _paletteWindow.ViewModel.ReloadAndSelectAsync(id);
            else
                await _paletteWindow.ViewModel.ReloadAsync();
            if (vm.DeletedPrompt != null)
                _paletteWindow.ViewModel.ShowDeleted(vm.DeletedPrompt);
            _paletteWindow.Activate();
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "Editing a prompt failed");
            _paletteWindow.ViewModel.ShowToast("The editor failed. The log has the details.", isError: true);
        }
    }

    // ── Pin / Delete ───────────────────────────────────────────────────

    private async void OnPinToggleRequested(Prompt prompt)
    {
        if (_services == null || _paletteWindow == null) return;

        prompt.IsPinned = !prompt.IsPinned;
        try
        {
            await _services.GetRequiredService<IPromptRepository>().UpdateAsync(prompt);
            _log?.Debug("Pin toggled for prompt {Id}, isPinned={Pinned}", prompt.Id, prompt.IsPinned);
        }
        catch (Exception ex)
        {
            prompt.IsPinned = !prompt.IsPinned;
            _log?.Error(ex, "OnPinToggleRequested failed for prompt {Id}", prompt.Id);
            _paletteWindow.ViewModel.ShowToast("Couldn't save the change", isError: true);
        }
        await _paletteWindow.ViewModel.LoadPromptsAsync();
    }

    private async void OnDeleteRequested(Prompt prompt)
    {
        _log?.Information("OnDeleteRequested: prompt={Id} '{Title}'", prompt.Id, prompt.Title);
        if (_services == null || _paletteWindow == null) return;

        try
        {
            _paletteWindow.SuppressDeactivate(true);
            try
            {
                if (!ConfirmDialog.Ask(_paletteWindow, $"Delete \"{prompt.Title}\"?", "Delete"))
                    return;
            }
            finally
            {
                _paletteWindow.SuppressDeactivate(false);
            }

            await _services.GetRequiredService<IPromptRepository>().DeleteAsync(prompt.Id);
            _log?.Information("Prompt {Id} deleted", prompt.Id);
            await _paletteWindow.ViewModel.ReloadAsync();
            _paletteWindow.ViewModel.ShowDeleted(prompt);
            _paletteWindow.Activate();
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "OnDeleteRequested failed for prompt {Id}", prompt.Id);
            _paletteWindow.ViewModel.ShowToast("Couldn't delete the prompt", isError: true);
        }
    }

    private async void OnUndoDeleteRequested(Prompt prompt)
    {
        if (_services == null || _paletteWindow == null) return;

        try
        {
            var id = await _services.GetRequiredService<IPromptRepository>().CreateAsync(prompt);
            _log?.Information("Deleted prompt restored as {Id}", id);
            await _paletteWindow.ViewModel.ReloadAndSelectAsync(id);
        }
        catch (Exception ex)
        {
            _log?.Error(ex, "Restoring a deleted prompt failed");
            _paletteWindow.ViewModel.ShowDeleted(prompt); // so that the user can try again
            _paletteWindow.ViewModel.ShowToast("Couldn't restore the prompt. Press Ctrl+Z to try again.", isError: true);
        }
    }

    // ── Auto-Update ──────────────────────────────────────────────────

    private async Task CheckForUpdatesAsync()
    {
        try
        {
            var updateService = _services!.GetRequiredService<IUpdateService>();
            var version = await updateService.CheckAndDownloadAsync();

            // The download can take minutes: settings changed meanwhile must stay
            Dispatcher.Invoke(() => UpdateSettings(s => s.LastUpdateCheckUtc = DateTime.UtcNow));

            if (version != null)
            {
                Dispatcher.Invoke(() =>
                {
                    ShowUpdateMenuItem(version);
                    _trayIcon?.ShowBalloonTip(
                        "Prompt Clipboard",
                        $"Update v{version} ready — right-click tray icon to restart",
                        BalloonIcon.Info);
                });
            }
        }
        catch (Exception ex)
        {
            _log?.Warning(ex, "Background update check failed");
        }
    }

    private void ShowUpdateMenuItem(string? version)
    {
        if (_paletteWindow is not null)
        {
            _paletteWindow.ViewModel.UpdateVersion = version;
        }

        if (_trayIcon?.ContextMenu == null || _updateMenuItem != null) return;

        var label = string.IsNullOrEmpty(version)
            ? "Update available — restart to apply"
            : $"Update v{version} — restart to apply";

        _updateMenuItem = new System.Windows.Controls.MenuItem { Header = label, FontWeight = FontWeights.Bold };
        _updateMenuItem.Click += (_, _) =>
        {
            var updateService = _services?.GetRequiredService<IUpdateService>();
            updateService?.ApplyAndRestart();
        };

        // Insert at the top of the context menu
        _trayIcon.ContextMenu.Items.Insert(0, _updateMenuItem);
        _trayIcon.ContextMenu.Items.Insert(1, new System.Windows.Controls.Separator());
    }

    // ── Shutdown ───────────────────────────────────────────────────────

    private void ExitApplication()
    {
        _log?.Information("=== Prompt Clipboard shutting down (user exit) ===");
        Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _log?.Information("=== OnExit ===");
        _showRequest?.Dispose();
        _hotkeyService?.Dispose();
        _trayIcon?.Dispose();
        _services?.Dispose();
        if (_ownsMutex)
        {
            _singleInstanceMutex?.ReleaseMutex();
            _ownsMutex = false;
        }
        _singleInstanceMutex?.Dispose();
        Log.CloseAndFlush();
        base.OnExit(e);
    }
}
