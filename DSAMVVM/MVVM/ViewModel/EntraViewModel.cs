using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Input;
using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Models;
using DSAMVVM.Core.Services.Graph;
using DSAMVVM.Core.Utilities;
using DSAMVVM.MVVM.Model;
using DSAMVVM.MVVM.Model.Config.UI;
using DSAMVVM.MVVM.Model.Entra;
using DSAMVVM.MVVM.Services.Status;
using DSAMVVM.MVVM.ViewModel.Cards;

namespace DSAMVVM.MVVM.ViewModel
{
    /// <summary>
    /// Coordinates Microsoft Entra ID authentication, Device/User search mode switching, and the Entra history card feed.
    /// </summary>
    public class EntraViewModel : ObservableObject, ISearchableViewModel, IDisposable
    {
        private static readonly string[] SignInScopes =
        [
            "User.Read",
            .. EntraService.RequiredDeviceScopes
        ];

        private const string ViewKey = "EntraView";

        private readonly IAuthenticationService _authService;
        private readonly IEntraService _entraService;
        private readonly ISettingsService _settingsSvc;
        private readonly IOutputTextSettingsProvider _notifier;
        private readonly IDeepLinkRoutingService _linkRouter;
        private readonly StatusBus _statusBus;

        public ObservableCollection<EntraCardItemBase> History { get; } = [];
        public bool HasHistory => History.Count > 0;

        /// <summary>
        /// Supported lookup modes in the Entra ID view.
        /// </summary>
        public enum EntraSearchMode
        {
            Device,
            User
        }

        private EntraSearchMode _searchMode = EntraSearchMode.Device;
        public EntraSearchMode SearchMode
        {
            get => _searchMode;
            set => UpdateMode(value);
        }

        public bool IsDeviceMode
        {
            get => _searchMode == EntraSearchMode.Device;
            set { if (value) UpdateMode(EntraSearchMode.Device); }
        }

        public bool IsUserMode
        {
            get => _searchMode == EntraSearchMode.User;
            set { if (value) UpdateMode(EntraSearchMode.User); }
        }

        public string QueryWatermark => IsUserMode
            ? "Search Entra Users..."
            : "Search Entra Devices...";

        private void UpdateMode(EntraSearchMode newMode)
        {
            if (_searchMode == newMode) return;
            _searchMode = newMode;
            OnPropertyChanged(nameof(SearchMode));
            OnPropertyChanged(nameof(IsDeviceMode));
            OnPropertyChanged(nameof(IsUserMode));
            OnPropertyChanged(nameof(QueryWatermark));
        }

        /// <summary>
        /// Sets the active Entra lookup mode and updates bound radio state and watermark text.
        /// </summary>
        public void SetSearchMode(EntraSearchMode newMode) => UpdateMode(newMode);

        /// <summary>
        /// Parses a mode token from navigation links or CLI arguments into an <see cref="EntraSearchMode"/>.
        /// </summary>
        public static EntraSearchMode? ParseSearchMode(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            var cleaned = text.Trim().ToLowerInvariant();
            if (cleaned.StartsWith("entraview.")) cleaned = cleaned["entraview.".Length..];
            else if (cleaned.StartsWith("entra.")) cleaned = cleaned["entra.".Length..];

            return cleaned switch
            {
                "device" or "devices" or "computer" => EntraSearchMode.Device,
                "user" or "users" or "person" => EntraSearchMode.User,
                _ => null
            };
        }

        private string? _error;
        public string? Error
        {
            get => _error;
            private set { _error = value; OnPropertyChanged(); }
        }

        private bool _isLoading;
        public bool IsLoading
        {
            get => _isLoading;
            private set { _isLoading = value; OnPropertyChanged(); }
        }

        private double _effectiveOutputFontSize = UiLimits.DefaultFontSize;
        public double EffectiveOutputFontSize
        {
            get => _effectiveOutputFontSize;
            private set
            {
                if (Math.Abs(_effectiveOutputFontSize - value) > 0.01)
                {
                    _effectiveOutputFontSize = value;
                    OnPropertyChanged();
                    OnPropertyChanged(nameof(Typography));
                }
            }
        }

        public CardTypography Typography => CardTypography.FromBase(EffectiveOutputFontSize);

        public bool IsAuthenticated => _authService.IsAuthenticated;
        public string AuthButtonText => IsAuthenticated ? "Sign out" : "Sign in";
        public string AccountDisplayText => IsAuthenticated && !string.IsNullOrWhiteSpace(_authService.CurrentAccountUpn)
            ? _authService.CurrentAccountUpn!
            : "Not signed in";

        public ICommand AuthToggleCommand { get; }
        public ICommand ClearCommand { get; }
        public ICommand ClearLogCommand { get; }
        public ICommand CollapseAllCommand { get; }
        public ICommand ExpandAllCommand { get; }
        public ICommand RemoveHistoryItemCommand { get; }
        public ICommand IncreaseFontCommand { get; }
        public ICommand DecreaseFontCommand { get; }
        public ICommand ResetFontCommand { get; }

        public EntraViewModel(
            IAuthenticationService authService,
            IEntraService entraService,
            ISettingsService settingsSvc,
            IOutputTextSettingsProvider notifier,
            IDeepLinkRoutingService linkRouter,
            StatusBus statusBus)
        {
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _entraService = entraService ?? throw new ArgumentNullException(nameof(entraService));
            _settingsSvc = settingsSvc ?? throw new ArgumentNullException(nameof(settingsSvc));
            _notifier = notifier ?? throw new ArgumentNullException(nameof(notifier));
            _linkRouter = linkRouter ?? throw new ArgumentNullException(nameof(linkRouter));
            _statusBus = statusBus ?? throw new ArgumentNullException(nameof(statusBus));

            _authService.AuthenticationStateChanged += OnAuthenticationStateChanged;

            AuthToggleCommand = new RelayCommand(async _ => await ExecuteAuthToggleAsync());
            ClearCommand = new RelayCommand(_ => ClearLog());
            ClearLogCommand = new RelayCommand(_ => ClearLog());
            CollapseAllCommand = new RelayCommand(_ => CollapseAll());
            ExpandAllCommand = new RelayCommand(_ => ExpandAll());
            RemoveHistoryItemCommand = new RelayCommand(param =>
            {
                if (param is EntraCardItemBase item)
                {
                    History.Remove(item);
                }
            });
            IncreaseFontCommand = new RelayCommand(_ => AdjustFont(+1));
            DecreaseFontCommand = new RelayCommand(_ => AdjustFont(-1));
            ResetFontCommand = new RelayCommand(_ => ResetFont());

            History.CollectionChanged += (_, _) => OnPropertyChanged(nameof(HasHistory));

            RefreshEffectiveFont();
            _notifier.Changed += OnOutputFontSettingsChanged;
        }

        private void OnAuthenticationStateChanged(bool isAuthenticated)
        {
            OnPropertyChanged(nameof(IsAuthenticated));
            OnPropertyChanged(nameof(AuthButtonText));
            OnPropertyChanged(nameof(AccountDisplayText));
        }

        private void OnOutputFontSettingsChanged(object? sender, EventArgs e) => RefreshEffectiveFont();
        private void RefreshEffectiveFont() => EffectiveOutputFontSize = _notifier.GetFontSize(ViewKey);

        private void AdjustFont(int delta)
        {
            var s = App.Settings;
            bool preferPerView = s.Ui.Font.ViewFontSizeOverride;

            _ = _settingsSvc.AdjustOutputFontSize(s, preferPerView ? ViewKey : null, delta, preferPerView);
            _settingsSvc.RequestSave(s, Path.Combine(Globals.g_AppDir, "settings.json"));

            _notifier.NotifyChanged();
        }

        private void ResetFont()
        {
            var s = App.Settings;
            bool preferPerView = s.Ui.Font.ViewFontSizeOverride;

            _settingsSvc.ResetOutputFontSize(s, preferPerView ? ViewKey : null, preferPerView, defaultSize: (int)UiLimits.DefaultFontSize);
            _settingsSvc.RequestSave(s, Path.Combine(Globals.g_AppDir, "settings.json"));

            _notifier.NotifyChanged();
        }

        // --- Search Flow ---

        /// <summary>
        /// Executes an Entra Device or User search using the active mode (or explicit context mode override)
        /// and appends the resulting card to the history feed.
        /// </summary>
        public async Task OnSearchUpdated(SearchContextDTO context, ISearchService searchService, SearchTarget target)
        {
            Error = null;

            if (target != SearchTarget.Entra || string.IsNullOrWhiteSpace(context.Query))
            {
                Error = "Invalid target or empty query.";
                Log.Warn(ViewKey, $"Search aborted: Invalid target ({target}) or empty query.");
                return;
            }

            var requestedMode = ParseSearchMode(context.Mode);
            if (requestedMode.HasValue)
            {
                UpdateMode(requestedMode.Value);
            }

            var activeMode = _searchMode;
            var effectiveContext = context with { Mode = activeMode.ToString() };

            try
            {
                IsLoading = true;
                Log.Info(ViewKey, $"Starting Entra {activeMode} search for '{context.Query}'");

                var rawResult = await searchService.SearchAsync(effectiveContext, target);

                foreach (var item in History)
                {
                    item.IsExpanded = false;
                }

                if (activeMode == EntraSearchMode.User)
                {
                    var userResult = rawResult as EntraUserSearchResult;
                    var entry = new EntraUserHistoryItemViewModel(
                        context.Query,
                        userResult,
                        _entraService,
                        _linkRouter)
                    {
                        IsExpanded = true
                    };

                    if (userResult is { Exists: true })
                    {
                        Log.Info(ViewKey, $"Entra user search for '{context.Query}' returned {userResult.Users.Count} user(s).");
                    }
                    else
                    {
                        Error = userResult?.ErrorMessage ?? "Entra user not found.";
                        Log.Warn(ViewKey, $"Entra user search completed with no matches for '{context.Query}'. Error: {Error}");
                    }

                    AddHistoryEntry(entry);
                }
                else
                {
                    var deviceResult = rawResult as EntraDeviceSearchResult;
                    var entry = new EntraHistoryItemViewModel(
                        context.Query,
                        deviceResult,
                        _entraService,
                        _linkRouter)
                    {
                        IsExpanded = true
                    };

                    if (deviceResult is { Exists: true })
                    {
                        Log.Info(ViewKey, $"Entra search for '{context.Query}' returned {deviceResult.Devices.Count} device(s).");
                    }
                    else
                    {
                        Error = deviceResult?.ErrorMessage ?? "Entra device not found.";
                        Log.Warn(ViewKey, $"Entra search completed with no matches for '{context.Query}'. Error: {Error}");
                    }

                    AddHistoryEntry(entry);
                }
            }
            catch (Exception ex)
            {
                Error = ex.Message;
                Log.Error(ViewKey, $"Exception during Entra {activeMode} search for '{context.Query}'", ex);

                foreach (var item in History)
                {
                    item.IsExpanded = false;
                }

                EntraCardItemBase failEntry = activeMode == EntraSearchMode.User
                    ? new EntraUserHistoryItemViewModel(
                        context.Query,
                        new EntraUserSearchResult { Query = context.Query, Exists = false, ErrorMessage = ex.Message },
                        _entraService,
                        _linkRouter)
                    {
                        IsExpanded = true
                    }
                    : new EntraHistoryItemViewModel(
                        context.Query,
                        new EntraDeviceSearchResult { Query = context.Query, Exists = false, ErrorMessage = ex.Message },
                        _entraService,
                        _linkRouter)
                    {
                        IsExpanded = true
                    };
                AddHistoryEntry(failEntry);
            }
            finally
            {
                IsLoading = false;
            }
        }

        private void AddHistoryEntry(EntraCardItemBase entry)
        {
            entry.RemoveRequested += item => History.Remove(item);
            History.Add(entry);
            while (History.Count > Globals.g_MaxFeedCap)
            {
                History.RemoveAt(0);
            }
        }

        /// <summary>
        /// Collapses all cards currently displayed in the Entra history feed.
        /// </summary>
        public void CollapseAll()
        {
            foreach (var item in History)
            {
                item.IsExpanded = false;
            }
        }

        /// <summary>
        /// Expands all cards currently displayed in the Entra history feed.
        /// </summary>
        public void ExpandAll()
        {
            foreach (var item in History)
            {
                item.IsExpanded = true;
            }
        }

        /// <summary>
        /// Clears all entries from the Entra history feed.
        /// </summary>
        public void ClearLog()
        {
            History.Clear();
        }

        private async Task ExecuteAuthToggleAsync()
        {
            if (_authService.IsAuthenticated)
            {
                await ExecuteSignOutAsync();
            }
            else
            {
                await ExecuteSignInAsync();
            }
        }

        private async Task ExecuteSignInAsync()
        {
            Log.Info(ViewKey, "Initiating Entra ID token request.");

            _statusBus.Report(new StatusItemBuilder()
                .Key("EntraAuth")
                .Level(StatusLevel.Info)
                .Text("Initializing Entra ID token request...")
                .Build());

            try
            {
                string token = await _authService.GetGraphAccessTokenAsync(SignInScopes);

                if (!string.IsNullOrWhiteSpace(token))
                {
                    Log.Success(ViewKey, "Entra ID sign-in completed successfully.");
                    OnPropertyChanged(nameof(IsAuthenticated));
                    OnPropertyChanged(nameof(AuthButtonText));
                    OnPropertyChanged(nameof(AccountDisplayText));

                    _statusBus.Report(new StatusItemBuilder()
                        .Key("EntraAuth")
                        .Level(StatusLevel.Success)
                        .Text("Successfully signed in.")
                        .Build());
                }
            }
            catch (Exception ex)
            {
                Log.Error(ViewKey, "Entra ID sign-in exception encountered.", ex);

                _statusBus.Report(new StatusItemBuilder()
                    .Key("EntraAuth")
                    .Level(StatusLevel.Error)
                    .Sticky(true)
                    .Text($"AUTH FAILED: {ex.Message}")
                    .Build());
            }
        }

        private async Task ExecuteSignOutAsync()
        {
            Log.Info(ViewKey, "Initiating Entra ID sign-out request.");

            try
            {
                await _authService.SignOutAsync();
                OnPropertyChanged(nameof(IsAuthenticated));
                OnPropertyChanged(nameof(AuthButtonText));
                OnPropertyChanged(nameof(AccountDisplayText));

                Log.Success(ViewKey, "Entra ID sign-out completed successfully.");

                _statusBus.Report(new StatusItemBuilder()
                    .Key("EntraAuth")
                    .Level(StatusLevel.Success)
                    .Text("Successfully signed out.")
                    .Build());
            }
            catch (Exception ex)
            {
                Log.Error(ViewKey, "Entra ID sign-out exception encountered.", ex);

                _statusBus.Report(new StatusItemBuilder()
                    .Key("EntraAuth")
                    .Level(StatusLevel.Error)
                    .Sticky(true)
                    .Text($"SIGN OUT FAILED: {ex.Message}")
                    .Build());
            }
        }

        private bool _disposed;
        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (_disposed) return;
            if (disposing)
            {
                _authService.AuthenticationStateChanged -= OnAuthenticationStateChanged;
                _notifier.Changed -= OnOutputFontSettingsChanged;
            }
            _disposed = true;
        }
    }
}