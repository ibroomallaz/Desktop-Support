using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Services.Updates;
using DSAMVVM.Core.Utilities;
using DSAMVVM.MVVM.Model;
using DSAMVVM.MVVM.Model.Config;
using DSAMVVM.MVVM.Services.Status;
using DSAMVVM.MVVM.Services.Updates;
using DSAMVVM.MVVM.View;
using DSAMVVM.MVVM.View.Helpers;
using DSAMVVM.MVVM.View.Overlays;
using DSAMVVM.MVVM.View.Resources;
using DSAMVVM.MVVM.ViewModel;
using DSAMVVM.MVVM.ViewModel.Overlays;
using H.NotifyIcon;
using Microsoft.Extensions.DependencyInjection;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Windows;
using System.Windows.Shell;

namespace DSAMVVM
{
    public partial class App
    {
        private IServiceProvider _serviceProvider = null!;
        private AppSettings? _settings;
        private int _persistOnceFlag;
        private SplashWindow? _splash;
        private TaskbarIcon? _appTrayIcon;
        private QuickSearchOverlayView? _quickSearchOverlay;
        private bool _isExiting;
        private readonly CancellationTokenSource _appCts = new();

        // Single Instance Identifiers
        private const string UniqueMutexName = "DSAMVVM_Mutex_Global_v1";
        private const string PipeName = "DSAMVVM_Pipe_Channel_v1";
        private Mutex? _mutex;

        public static IServiceProvider Services { get; private set; } = null!;
        public static AppSettings Settings
        {
            get => ((App)Current)._settings ??= new AppSettings();
            set => ((App)Current)._settings = value;
        }

        // Stores command-line arguments passed during application startup
        public static string[] StartupArgs { get; private set; } = [];

        // Global flag to check if we just arrived from an update
        public static bool WasJustUpdated => HasArg("-updated");

        public App()
        {
            DispatcherUnhandledException += (_, _) => TryPersistSettingsOnce();
            AppDomain.CurrentDomain.UnhandledException += (_, _) => TryPersistSettingsOnce();
        }

        protected override async void OnStartup(StartupEventArgs e)
        {
            // 1. Single Instance Check
            _mutex = new Mutex(true, UniqueMutexName, out bool isNewInstance);

            if (!isNewInstance)
            {
                // App is already running. Send args to the existing instance and shut down.
                await SendArgsToFirstInstanceAsync(e.Args);
                Shutdown();
                return;
            }

            // 2. Start listening for arguments from future instances (Jump List clicks)
            _ = Task.Run(ListenForArgumentsAsync);

            base.OnStartup(e);

            // Capture initial arguments
            if (e.Args.Length > 0)
            {
                StartupArgs = e.Args;
            }
            ConfigureJumpList();

            // 3. Normal Startup Sequence
            _splash = new SplashWindow();
            _splash.SourceInitialized += (_, _) =>
            {
                var area = SystemParameters.WorkArea;
                _splash.Left = area.Left + (area.Width - _splash.Width) / 2;
                _splash.Top = area.Top + (area.Height - _splash.Height) / 2;
            };
            _splash.Show();
            _splash.UpdateStatus(Strings.Splash_Status_Starting);

            Stopwatch sw = Stopwatch.StartNew();

            ConfigureServices();
            Services = _serviceProvider;
            Mark("Loading services");

            if (!AppDirectoryHelper.TryEnsureCoreDirs(out var ensureErr) && !string.IsNullOrWhiteSpace(ensureErr))
            {
                MessageBox.Show(
                    $"Some application folders could not be created.\n\nDetails: {ensureErr}",
                    "Startup Warning",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            var bus = _serviceProvider.GetRequiredService<StatusBus>();
            UiNotify.Initialize(bus.Report, bus.RemoveByKey, bus.Clear);
            Log.Initialize(_serviceProvider.GetRequiredService<IAppLogger>(), min: AppLogLevel.Debug);
            Mark("Logger ready");

            var settingsSvc = _serviceProvider.GetRequiredService<ISettingsService>();
            try
            {
                _ = Mark("Loading settings");
                _settings = await settingsSvc.LoadAsync(Globals.g_SettingsPath).ConfigureAwait(true);
                _settings.ApplyDefaultsAndClamp();
                Log.ApplySettings(_settings);
                Mark("Settings loaded");
            }
            catch (Exception ex)
            {
                Log.Warn("Settings", $"Early settings load failed, using defaults: {ex.Message}");
                _settings = new AppSettings();
                _settings.ApplyDefaultsAndClamp();
                Log.ApplySettings(_settings);
                Mark("Using default settings");
            }

            SessionEnding += App_SessionEnding;

            try
            {
                var updateUi = _serviceProvider.GetRequiredService<VersionCheckerUI>();
                _splash.UpdateStatus(Strings.Splash_Status_CheckingUpdates);
                _ = Mark("Update check start");

                var updateTask = updateUi.EnforceRequiredAsync();
                var firstChance = await Task.WhenAny(updateTask, Task.Delay(TimeSpan.FromSeconds(3))).ConfigureAwait(true);

                if (firstChance == updateTask)
                {
                    await updateTask.ConfigureAwait(true);
                    if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
                    Mark("Update check done");
                }
                else
                {
                    Log.Warn("UpdateCheck", "Update check exceeded 3s; proceeding to start application without blocking.");
                    _ = updateTask.ContinueWith(t =>
                    {
                        if (t is { IsFaulted: true, Exception: not null })
                        {
                            Log.Warn("UpdateCheck", $"Required update check (background) failed: {t.Exception.InnerException?.Message ?? t.Exception.Message}");
                        }
                    }, TaskScheduler.Default);
                }
            }
            catch (Exception ex)
            {
                Log.Warn("UpdateCheck", $"Required update check failed to run: {ex.Message}");
            }

            var mainVM = _serviceProvider.GetRequiredService<MainViewModel>();
            var mainWindow = new MainWindow { DataContext = mainVM };
            MainWindow = mainWindow;

            InitializeTrayIcon(mainVM);

            // --- QUICKSEARCH INITIALIZATION ---
            var quickSearch = Services.GetRequiredService<IQuickSearchService>();

            // QuickSearchService raises this on the UI thread (it captures the clipboard there), so no marshaling.
            quickSearch.QuickSearchTriggered += (_, capturedText) =>
            {
                // A capture still in flight when the main window closed must not rebuild the overlay:
                // a new window would keep the exiting process alive.
                if (_isExiting || Dispatcher.HasShutdownStarted) return;

                var shown = Stopwatch.StartNew();
                GetOrCreateQuickSearchOverlay().ShowFor(capturedText);

                // Logged once the frame has rendered, so it measures what the user actually waits for
                Dispatcher.BeginInvoke(
                    () => Log.Debug("QuickSearch", $"Overlay shown in {shown.ElapsedMilliseconds} ms"),
                    System.Windows.Threading.DispatcherPriority.Background);
            };

            quickSearch.Configure(Settings.QuickSearch);

            // Handle initial view routing
            if (StartupArgs.Length > 0)
            {
                mainVM.ProcessArgs(StartupArgs);
            }
            else
            {
                // Default view if no arguments provided
                mainVM.SelectedView = AppView.Home;
            }

            mainWindow.ContentRendered += (_, _) =>
            {
                Mark("First window rendered");

                try { _splash?.FadeOutAndClose(); _splash = null; }
                catch
                {
                    // ignored
                }

                Dispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        var updateUi = _serviceProvider.GetRequiredService<VersionCheckerUI>();
                        await updateUi.CheckAsync().ConfigureAwait(true);
                    }
                    catch (Exception ex)
                    {
                        Log.Warn("UpdateCheck", $"Optional update check failed: {ex.Message}");
                    }
                }, System.Windows.Threading.DispatcherPriority.Background);

                try { mainVM.BootstrapInitialView(); } catch (Exception ex) { Log.Warn("Bootstrap", ex.Message); }
                try { mainVM.StartWarmup(); } catch (Exception ex) { Log.Warn("Warmup", ex.Message); }

                Dispatcher.BeginInvoke(async () =>
                {
                    try
                    {
                        if (mainVM.SelectedView == AppView.Links) return;
                        await mainVM.LinksVM.EnsureLoadedAsync().ConfigureAwait(true);
                    }
                    catch (Exception ex) { Log.Warn("LinksWarmup", ex.Message); }
                }, System.Windows.Threading.DispatcherPriority.Background);

                // Build the Quick Search overlay once while idle so the first double-tap is as fast as the rest.
                // If Quick Search is enabled later, the first trigger builds it on demand instead.
                Dispatcher.BeginInvoke(() =>
                {
                    try
                    {
                        if (!Settings.QuickSearch.Enabled || _isExiting) return;
                        GetOrCreateQuickSearchOverlay().Prewarm();
                        Mark("QuickSearch overlay prewarmed");
                    }
                    catch (Exception ex) { Log.Warn("QuickSearchWarmup", ex.Message); }
                }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            };

            mainWindow.Closed += (_, _) =>
            {
                TryPersistSettingsOnce();

                // The cached overlay is only ever hidden; destroy it so the app can terminate cleanly
                _isExiting = true;
                _quickSearchOverlay?.ForceClose();
                _quickSearchOverlay = null;
            };
            mainWindow.Show();
            Mark("Window shown");

            // Dispatches background Temp folder cleanup task
            try
            {
                var updaterService = _serviceProvider.GetRequiredService<IUpdaterService>();
                _ = updaterService.CleanupOldUpdatesAsync();
                Log.Debug("Startup", "Dispatched background Temp folder cleanup task");
            }
            catch (Exception ex)
            {
                Log.Warn("Startup", $"Failed to dispatch temp folder cleanup: {ex.Message}");
            }

            try
            {
                var scheduler = _serviceProvider.GetRequiredService<VersionUpdateScheduler>();
                scheduler.Start(TimeSpan.FromHours(6), runImmediately: false);
                Mark("Background update scheduler started");
            }
            catch (Exception ex)
            {
                Log.Warn("UpdateScheduler", $"Startup schedule failed: {ex.Message}");
            }

            return;

            long Mark(string label)
            {
                var ms = sw.ElapsedMilliseconds;
                Log.Debug("Startup", $"{label} @ {ms} ms");
                _splash?.UpdateStatus(label + "…");
                return ms;
            }
        }

        // --- COMPONENT INITIALIZATION ---

        /// <summary>
        /// The single Quick Search overlay. Built once and shown/hidden on each trigger instead of being
        /// recreated, so opening it never pays for XAML parsing, HWND creation or first layout.
        /// </summary>
        private QuickSearchOverlayView GetOrCreateQuickSearchOverlay()
        {
            if (_quickSearchOverlay is { IsClosed: false }) return _quickSearchOverlay;

            return _quickSearchOverlay = new QuickSearchOverlayView(
                _serviceProvider.GetRequiredService<QuickSearchOverlayViewModel>());
        }

        private void InitializeTrayIcon(MainViewModel mainVM)
        {
            // Respect the user's setting on startup
            if (!Settings.Ui.Tray.EnableTrayIcon) return;

            try
            {
                if (TryFindResource("GlobalAppTrayIcon") is not TaskbarIcon trayIcon) return;

                _appTrayIcon = trayIcon;
                _appTrayIcon.DataContext = mainVM;

                // EXPLICITLY pass the ViewModel to the ContextMenu so the bindings never fail
                if (_appTrayIcon.ContextMenu is { } menu)
                {
                    menu.DataContext = mainVM;
                }

                _appTrayIcon.ForceCreate();
            }
            catch (Exception ex)
            {
                Log.Warn("TrayIcon", $"Failed to initialize system tray icon: {ex.Message}");
            }
        }

        // Called dynamically by SettingsViewModel when the user clicks "Apply"
        public void ToggleTrayIcon(bool enable)
        {
            if (_appTrayIcon != null)
            {
                // If it already exists, just hide or show it instead of destroying the object entirely
                _appTrayIcon.Visibility = enable ? Visibility.Visible : Visibility.Collapsed;
                return;
            }

            // If it was never created (e.g., they started the app with it disabled), create it now
            if (!enable) return;

            var mainVM = Services.GetService<MainViewModel>();
            if (mainVM != null)
            {
                InitializeTrayIcon(mainVM);
            }
        }

        // --- SINGLE INSTANCE LOGIC: CLIENT ---
        private static async Task SendArgsToFirstInstanceAsync(string[] args)
        {
            try
            {
                await using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out);
                await client.ConnectAsync(1000);

                await using var writer = new StreamWriter(client);
                writer.AutoFlush = true;

                // If there are no args, send a dummy "WAKE_UP" signal so the server still triggers
                var payload = args.Length > 0 ? string.Join(" ", args) : "WAKE_UP";
                await writer.WriteLineAsync(payload);
            }
            catch (Exception)
            {
                // Silently fail if connection drops; app will just exit
            }
        }

        // --- SINGLE INSTANCE LOGIC: SERVER ---
        private async Task ListenForArgumentsAsync()
        {
            while (!_appCts.IsCancellationRequested)
            {
                try
                {
                    await using var server = new NamedPipeServerStream(PipeName, PipeDirection.In);
                    await server.WaitForConnectionAsync(_appCts.Token).ConfigureAwait(false);

                    using var reader = new StreamReader(server);
                    var line = await reader.ReadLineAsync(_appCts.Token).ConfigureAwait(false);

                    // Parse the arguments, stripping out our dummy wake-up signal if it's there
                    var argsToPass = string.IsNullOrWhiteSpace(line) || line == "WAKE_UP"
                        ? []
                        : line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                    // ALWAYS fire the handler so the window snaps to the front, even if args are empty
                    Dispatcher.Invoke(() => HandleExternalArgs(argsToPass));
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch
                {
                    // Ignore pipe errors to keep server alive
                }
            }
        }

        // --- SINGLE INSTANCE LOGIC: HANDLER ---
        private void HandleExternalArgs(string[] args)
        {
            // Update static args for context
            StartupArgs = args;

            // Force window to front
            if (MainWindow is { } w)
            {
                w.Show();

                if (w.WindowState == WindowState.Minimized)
                    w.WindowState = WindowState.Normal;

                w.Activate();
                w.Topmost = true;
                w.Topmost = false;
                w.Focus();
            }

            // Delegate routing to ViewModel
            var mainVM = Services.GetService<MainViewModel>();
            mainVM?.ProcessArgs(args);
        }

        private static void ConfigureJumpList()
        {
            try
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName;

                var jumpList = new JumpList
                {
                    ShowFrequentCategory = false,
                    ShowRecentCategory = false
                };

                // --- Search Items ---
                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_SearchUsers_Title,
                    Description = Strings.JumpList_SearchUsers_Desc,
                    Arguments = "--mode user",
                    CustomCategory = Strings.JumpList_Category_Search,
                    IconResourcePath = exePath
                });

                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_SearchComputers_Title,
                    Description = Strings.JumpList_SearchComputers_Desc,
                    Arguments = "--mode computer",
                    CustomCategory = Strings.JumpList_Category_Search,
                    IconResourcePath = exePath
                });

                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_SearchGroups_Title,
                    Description = Strings.JumpList_SearchGroups_Desc,
                    Arguments = "--mode group",
                    CustomCategory = Strings.JumpList_Category_Search,
                    IconResourcePath = exePath
                });

                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_SearchEntra_Title,
                    Description = Strings.JumpList_SearchEntra_Desc,
                    Arguments = "--mode entra",
                    CustomCategory = Strings.JumpList_Category_Search,
                    IconResourcePath = exePath
                });
                // --- "Resources" Item ---
                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_QuickLinks_Title,
                    Description = Strings.JumpList_QuickLinks_Desc,
                    Arguments = "--mode links",
                    CustomCategory = Strings.JumpList_Category_Resources,
                    IconResourcePath = exePath
                });

                // -- "Application" --
                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_CheckUpdates_Title,
                    Description = Strings.JumpList_CheckUpdates_Desc,
                    Arguments = "--mode update",
                    CustomCategory = Strings.JumpList_Category_Application,
                    IconResourcePath = exePath
                });
                // --- Settings Item ---
                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_Settings_Title,
                    Description = Strings.JumpList_Settings_Desc,
                    Arguments = "--mode settings",
                    CustomCategory = Strings.JumpList_Category_Application,
                    IconResourcePath = exePath
                });
                // --- Rescue: window off-screen / wrong size ---
                jumpList.JumpItems.Add(new JumpTask
                {
                    Title = Strings.JumpList_ResetWindow_Title,
                    Description = Strings.JumpList_ResetWindow_Desc,
                    Arguments = WindowPlacementHelper.ResetWindowArg,
                    CustomCategory = Strings.JumpList_Category_Application,
                    IconResourcePath = exePath
                });

                JumpList.SetJumpList(Current, jumpList);
            }
            catch (Exception ex)
            {
                Log.Warn("JumpList", $"Failed to configure Jump List: {ex.Message}");
            }
        }

        public static bool HasArg(string arg)
        {
            return StartupArgs.Any(a => a.Equals(arg, StringComparison.OrdinalIgnoreCase));
        }

        protected override void OnExit(ExitEventArgs e)
        {
            _appCts.Cancel();
            _appCts.Dispose();

            try { _serviceProvider.GetService<ISettingsService>()?.FlushPendingSaves(); }
            catch
            {
                // ignored
            }

            TryPersistSettingsOnce();

            _serviceProvider.GetService<VersionUpdateScheduler>()?.Dispose();

            _serviceProvider.GetService<IQuickSearchService>()?.Stop();

            if (_serviceProvider.GetService<IAppLogger>() is FileLogger fl)
            {
                fl.Dispose();
            }

            _appTrayIcon?.Dispose();

            // Release Mutex on exit
            _mutex?.Dispose();

            base.OnExit(e);
        }

        private void App_SessionEnding(object? sender, SessionEndingCancelEventArgs e)
        {
            try { TryPersistSettingsOnce(); }
            catch
            {
                // ignored
            }
        }

        private void TryPersistSettingsOnce()
        {
            if (Interlocked.Exchange(ref _persistOnceFlag, 1) == 1) return;
            TryPersistSettings();
        }

        private void TryPersistSettings()
        {
            try
            {
                if (_settings is null) return;

                var settingsSvc = _serviceProvider.GetRequiredService<ISettingsService>();
                settingsSvc.SaveAsync(_settings, Globals.g_SettingsPath).GetAwaiter().GetResult();

                _serviceProvider.GetService<IOutputTextSettingsProvider>()?.NotifyChanged();
            }
            catch (Exception ex)
            {
                Log.Warn("SettingsPersist", $"Unable to persist settings on shutdown: {ex.Message}");
            }
        }

        private void ConfigureServices()
        {
            var services = new ServiceCollection();

            services.AddCoreServices();
            services.AddViewModels();

            _serviceProvider = services.BuildServiceProvider();
        }
    }
}
