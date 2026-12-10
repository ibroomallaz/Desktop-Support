using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Models;
using DSAMVVM.Core.Services.Graph;
using DSAMVVM.Core.Utilities;
using DSAMVVM.MVVM.Model.AD;
using DSAMVVM.MVVM.Model.Data;
using DSAMVVM.MVVM.Model.Entra;
using DSAMVVM.MVVM.ViewModel.Cards;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DSAMVVM.MVVM.ViewModel.Overlays
{
    public class QuickSearchOverlayViewModel : ObservableObject
    {
        private readonly ISearchService _searchService;
        private readonly IADService _adService;
        private readonly IDepartmentService _deptService;
        private readonly IEntraService _entraService;
        private readonly IAuthenticationService _authService;
        private readonly IDeepLinkRoutingService _linkRouter;

        private string? _pendingEntraQuery;
        private EntraViewModel.EntraSearchMode? _pendingEntraMode;

        // The overlay window is reused, so async work can outlive the open it was started in.
        // _sessionId: bumped on every open/dismiss. _searchVersion: bumped on every open/dismiss AND every
        // search start, so only the latest search in the current session may write results.
        private int _sessionId;
        private int _searchVersion;

        public string ViewKey { get; } = "QuickSearchView";

        public Action? CloseAction { get; set; }
        public Action? ReactivateAction { get; set; }
        public bool SuppressDeactivateClose { get; private set; }

        private string _searchText = string.Empty;
        public string SearchText
        {
            get => _searchText;
            set
            {
                if (Set(ref _searchText, value))
                {
                    OnPropertyChanged(nameof(HasSearchText));
                }
            }
        }
        public bool HasSearchText => !string.IsNullOrWhiteSpace(SearchText);

        private bool _isEntraSelected;
        public bool IsEntraSelected
        {
            get => _isEntraSelected;
            set
            {
                if (!Set(ref _isEntraSelected, value)) return;
                OnPropertyChanged(nameof(IsAdSelected));
                OnPropertyChanged(nameof(ShowEntraTargets));
                OnPropertyChanged(nameof(ShowAdTargets));
                OnPropertyChanged(nameof(EntraUserShortcutText));
                OnPropertyChanged(nameof(EntraDeviceShortcutText));
            }
        }
        public bool IsAdSelected => !IsEntraSelected;

        private bool _isAltHeld;
        public bool IsAltHeld
        {
            get => _isAltHeld;
            set
            {
                if (!Set(ref _isAltHeld, value)) return;
                OnPropertyChanged(nameof(ShowEntraTargets));
                OnPropertyChanged(nameof(ShowAdTargets));
                OnPropertyChanged(nameof(EntraUserShortcutText));
                OnPropertyChanged(nameof(EntraDeviceShortcutText));
            }
        }

        public bool ShowEntraTargets => IsEntraSelected || IsAltHeld;
        public bool ShowAdTargets => !ShowEntraTargets;

        public string EntraUserShortcutText => IsAltHeld ? "Alt + Enter" : "Enter";
        public string EntraDeviceShortcutText => IsAltHeld ? "Alt + Shift + Enter" : "Shift + Enter";

        private bool _isSearching;
        public bool IsSearching
        {
            get => _isSearching;
            set
            {
                if (Set(ref _isSearching, value))
                {
                    OnPropertyChanged(nameof(ShowResultContainer));
                }
            }
        }

        private string _searchingLabel = "Searching Active Directory...";
        public string SearchingLabel
        {
            get => _searchingLabel;
            private set => Set(ref _searchingLabel, value);
        }

        private bool _requiresEntraAuth;
        public bool RequiresEntraAuth
        {
            get => _requiresEntraAuth;
            private set
            {
                if (Set(ref _requiresEntraAuth, value))
                {
                    OnPropertyChanged(nameof(ShowResultContainer));
                }
            }
        }

        private bool _isAuthenticatingEntra;
        public bool IsAuthenticatingEntra
        {
            get => _isAuthenticatingEntra;
            private set => Set(ref _isAuthenticatingEntra, value);
        }

        public string EntraAuthPromptMessage => _pendingEntraMode == EntraViewModel.EntraSearchMode.Device
            ? "Sign in with your Microsoft Entra ID account to search Entra devices."
            : "Sign in with your Microsoft Entra ID account to search Entra users.";

        private object? _resultCard;
        public object? ResultCard
        {
            get => _resultCard;
            private set
            {
                if (!Set(ref _resultCard, value)) return;
                OnPropertyChanged(nameof(HasResult));
                OnPropertyChanged(nameof(ShowResultContainer));
            }
        }
        public bool HasResult => ResultCard != null;

        private string? _errorMessage;
        public string? ErrorMessage
        {
            get => _errorMessage;
            private set
            {
                if (!Set(ref _errorMessage, value)) return;
                OnPropertyChanged(nameof(HasError));
                OnPropertyChanged(nameof(ShowResultContainer));
            }
        }
        public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

        public bool ShowResultContainer => IsSearching || HasResult || HasError || RequiresEntraAuth;

        // Commands
        public ICommand OpenInMainAppCommand { get; }
        public ICommand ClearSearchCommand { get; }
        public ICommand SelectAdSourceCommand { get; }
        public ICommand SelectEntraSourceCommand { get; }
        public ICommand ToggleSourceCommand { get; }
        public ICommand SignInAndRetryEntraCommand { get; }

        public QuickSearchOverlayViewModel(
            ISearchService searchService,
            IADService adService,
            IDepartmentService deptService,
            IEntraService entraService,
            IAuthenticationService authService,
            IDeepLinkRoutingService linkRouter)
        {
            _searchService = searchService ?? throw new ArgumentNullException(nameof(searchService));
            _adService = adService ?? throw new ArgumentNullException(nameof(adService));
            _deptService = deptService ?? throw new ArgumentNullException(nameof(deptService));
            _entraService = entraService ?? throw new ArgumentNullException(nameof(entraService));
            _authService = authService ?? throw new ArgumentNullException(nameof(authService));
            _linkRouter = linkRouter ?? throw new ArgumentNullException(nameof(linkRouter));

            SelectAdSourceCommand = new RelayCommand(_ => IsEntraSelected = false);
            SelectEntraSourceCommand = new RelayCommand(_ => IsEntraSelected = true);
            ToggleSourceCommand = new RelayCommand(_ => IsEntraSelected = !IsEntraSelected);
            SignInAndRetryEntraCommand = new AsyncRelayCommand(_ => SignInAndRetryEntraAsync());

            ClearSearchCommand = new RelayCommand(_ =>
            {
                SearchText = string.Empty;
                ResultCard = null;
                ErrorMessage = null;
                RequiresEntraAuth = false;
                _pendingEntraQuery = null;
                _pendingEntraMode = null;
            });

            OpenInMainAppCommand = new RelayCommand(_ =>
            {
                switch (ResultCard)
                {
                    case UserHistoryItemViewModel userVm:
                        _linkRouter.RequestNavigation("user", userVm.NetId);
                        break;
                    case ComputerHistoryItemViewModel compVm:
                        _linkRouter.RequestNavigation("computer", compVm.ComputerName);
                        break;
                    case GroupHistoryItemViewModel groupVm:
                        string query = !string.IsNullOrWhiteSpace(groupVm.Query)
                            ? groupVm.Query
                            : groupVm.Mode switch
                            {
                                GroupViewModel.GroupSearchMode.Department => groupVm.DeptNumber,
                                GroupViewModel.GroupSearchMode.Division => groupVm.DivCode,
                                GroupViewModel.GroupSearchMode.GroupMembers => !string.IsNullOrWhiteSpace(groupVm.NormalizedGroupName) ? groupVm.NormalizedGroupName : groupVm.Query,
                                _ => groupVm.PrimaryHeaderTitle
                            };
                        _linkRouter.RequestNavigation($"group/{groupVm.Mode}", query);
                        break;
                    case EntraUserHistoryItemViewModel entraUserVm:
                        string entraUserTarget = !string.IsNullOrWhiteSpace(entraUserVm.UserPrincipalName)
                            ? entraUserVm.UserPrincipalName
                            : (!string.IsNullOrWhiteSpace(entraUserVm.ObjectId) ? entraUserVm.ObjectId : entraUserVm.Query);
                        _linkRouter.RequestNavigation("entra/user", entraUserTarget);
                        break;
                    case EntraHistoryItemViewModel entraDeviceVm:
                        string entraDeviceTarget = !string.IsNullOrWhiteSpace(entraDeviceVm.DeviceName)
                            ? entraDeviceVm.DeviceName
                            : (!string.IsNullOrWhiteSpace(entraDeviceVm.ObjectId) ? entraDeviceVm.ObjectId : entraDeviceVm.Query);
                        _linkRouter.RequestNavigation("entra/device", entraDeviceTarget);
                        break;
                }

                CloseAction?.Invoke();
            });
        }

        /// <summary>
        /// Returns the overlay to its fresh-open state. The window is reused across opens, so every show
        /// (and every dismiss) calls this. Bumping the session id makes any search still running from the
        /// previous session discard its result instead of writing it into this one.
        /// </summary>
        public void ResetForNewSession(string? capturedText)
        {
            _sessionId++;
            _searchVersion++;

            // A sign-in still pending from the previous session must not stop this one from closing on click-away
            SuppressDeactivateClose = false;
            IsSearching = false;
            RequiresEntraAuth = false;
            ErrorMessage = null;
            ResultCard = null;
            _pendingEntraQuery = null;
            _pendingEntraMode = null;
            IsAltHeld = false;
            IsEntraSelected = false;

            LoadCapturedText(capturedText);
        }

        public void LoadCapturedText(string? text)
        {
            SearchText = SanitizeCapturedText(text);
        }

        private static string SanitizeCapturedText(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var cleaned = text.Trim();
            if (cleaned.Length > 100) return string.Empty;

            cleaned = cleaned.Replace("\r", " ").Replace("\n", " ").Replace("\t", " ");
            return cleaned;
        }

        public async Task ExecuteInlineSearchAsync(
            AppView category,
            FrameworkElement? anchorElement = null,
            EntraViewModel.EntraSearchMode? entraMode = null)
        {
            var query = SearchText.Trim();
            if (string.IsNullOrWhiteSpace(query)) return;

            if (category == AppView.Group)
            {
                PromptGroupSearchMenu(query, anchorElement);
            }
            else
            {
                await RunTargetedSearchAsync(query, category, null, entraMode);
            }
        }

        private void PromptGroupSearchMenu(string query, FrameworkElement? anchorElement)
        {
            int session = _sessionId;

            Application.Current.Dispatcher.InvokeAsync(() =>
            {
                if (session != _sessionId) return; // dismissed before the menu could open
                var activeWindow = Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive);

                var menu = new ContextMenu
                {
                    PlacementTarget = anchorElement ?? activeWindow,
                    Placement = anchorElement != null
                        ? System.Windows.Controls.Primitives.PlacementMode.Bottom
                        : System.Windows.Controls.Primitives.PlacementMode.MousePoint,
                    IsOpen = true
                };

                AddMenuItem($"1. Search '{query}' in User's MIM Groups", "MIM", "1");
                AddMenuItem($"2. Search '{query}' in AD Group Members", "AD", "2");
                AddMenuItem($"3. Search '{query}' in Department Support", "DEPT", "3");
                AddMenuItem($"4. Search '{query}' in Division Support", "DIV", "4");

                menu.KeyDown += async (_, e) =>
                {
                    string? mode = e.Key switch
                    {
                        Key.D1 or Key.NumPad1 => "MIM",
                        Key.D2 or Key.NumPad2 => "AD",
                        Key.D3 or Key.NumPad3 => "DEPT",
                        Key.D4 or Key.NumPad4 => "DIV",
                        _ => null
                    };

                    if (mode == null) return;
                    e.Handled = true;
                    menu.IsOpen = false;
                    if (session == _sessionId) await RunTargetedSearchAsync(query, AppView.Group, mode, null);
                };

                Application.Current.Dispatcher.BeginInvoke(new Action(() =>
                {
                    menu.Focus();
                }), System.Windows.Threading.DispatcherPriority.Input);

                return;

                void AddMenuItem(string header, string modeIdentifier, string inputGesture)
                {
                    var item = new MenuItem
                    {
                        Header = header,
                        InputGestureText = inputGesture
                    };
                    item.Click += async (_, _) =>
                    {
                        if (session == _sessionId) await RunTargetedSearchAsync(query, AppView.Group, modeIdentifier, null);
                    };
                    menu.Items.Add(item);
                }
            });
        }

        /// <summary>
        /// What a search produced. The per-target search methods only build one of these and never touch
        /// UI state, so the stale-result guard in <see cref="RunTargetedSearchAsync"/> covers every branch.
        /// </summary>
        private sealed record SearchOutcome(object? Card = null, string? Error = null, bool NeedsEntraAuth = false);

        private async Task RunTargetedSearchAsync(
            string query,
            AppView category,
            string? groupMode,
            EntraViewModel.EntraSearchMode? entraMode)
        {
            SearchingLabel = category == AppView.Entra
                ? "Searching Microsoft Entra ID..."
                : "Searching Active Directory...";

            IsSearching = true;
            RequiresEntraAuth = false;
            ErrorMessage = null;
            ResultCard = null;

            // If a newer search started, or the overlay was dismissed/reopened while this one was running,
            // drop the outcome instead of overwriting the newer state.
            int version = ++_searchVersion;
            var effectiveEntraMode = entraMode ?? EntraViewModel.EntraSearchMode.User;

            SearchOutcome outcome;
            try
            {
                Log.Info("QuickSearch", $"Targeted inline search started for '{query}' (View: {category}, Mode: {groupMode ?? entraMode?.ToString() ?? "N/A"})");

                outcome = category switch
                {
                    AppView.User => await SearchUserAsync(query),
                    AppView.Computer => await SearchComputerAsync(query),
                    AppView.Group => await SearchGroupAsync(query, groupMode),
                    AppView.Entra => await SearchEntraAsync(query, effectiveEntraMode),
                    _ => new SearchOutcome(Error: $"Quick Search doesn't support searching '{category}'.")
                };
            }
            catch (Exception ex)
            {
                Log.Error("QuickSearch", $"Quick search failed for '{query}'", ex);
                outcome = new SearchOutcome(Error: $"Search failed: {ex.Message}");
            }

            // The single stale-result check: everything below writes UI state
            if (version != _searchVersion) return;

            IsSearching = false;

            if (outcome.NeedsEntraAuth)
            {
                _pendingEntraQuery = query;
                _pendingEntraMode = effectiveEntraMode;
                OnPropertyChanged(nameof(EntraAuthPromptMessage));
                RequiresEntraAuth = true;
                return;
            }

            ResultCard = outcome.Card;
            ErrorMessage = outcome.Card is null ? outcome.Error : null;
        }

        private async Task<SearchOutcome> SearchUserAsync(string query)
        {
            var user = await _searchService.SearchAsync(new SearchContextDTO(query), SearchTarget.User) as ADUserInfo;
            if (user is not { Exists: true })
                return new SearchOutcome(Error: user?.ErrorMessage ?? $"User '{query}' was not found in Active Directory.");

            var vm = new UserHistoryItemViewModel(query, user, _adService, _deptService, _linkRouter);
            await vm.LoadDepartmentDetailsAsync();
            return new SearchOutcome(Card: vm);
        }

        private async Task<SearchOutcome> SearchComputerAsync(string query)
        {
            var comp = await _searchService.SearchAsync(new SearchContextDTO(query), SearchTarget.Computer) as ADComputerInfo;
            return comp is { Exists: true }
                ? new SearchOutcome(Card: new ComputerHistoryItemViewModel(query, comp, _adService))
                : new SearchOutcome(Error: comp?.ErrorMessage ?? $"Computer '{query}' was not found in Active Directory.");
        }

        private async Task<SearchOutcome> SearchGroupAsync(string query, string? groupMode)
        {
            _searchService.AddToHistory(query, SearchTarget.Group);

            switch (groupMode)
            {
                case "MIM":
                {
                    var res = await _adService.GetUserMimGroupsAsync(query);
                    var vm = GroupHistoryItemViewModel.CreateUserMim(query, res, _adService, _deptService, _linkRouter);
                    return FromGroupCard(vm, $"No MIM groups found for user '{query}'.");
                }
                case "AD":
                {
                    var groupName = query.Length == 4 && query.All(char.IsDigit) ? $"UA-MIM-0{query}" : query;
                    var res = await _adService.GetGroupAsync(groupName);
                    var vm = GroupHistoryItemViewModel.CreateGroupMembers(query, groupName, res, _adService, _deptService, _linkRouter);
                    return FromGroupCard(vm, $"Group '{groupName}' not found in Active Directory.");
                }
                case "DEPT":
                {
                    var dept = await _deptService.GetDepartmentAsync(query);
                    SupportTeam? team = null;
                    if (dept != null)
                    {
                        var teamName = await _deptService.GetTeamAsync(dept.Number);
                        if (!string.IsNullOrWhiteSpace(teamName))
                            team = await _deptService.GetSupportTeamAsync(teamName.Trim());
                    }
                    var vm = GroupHistoryItemViewModel.CreateDepartment(query, dept, team, _adService, _deptService, _linkRouter);
                    return FromGroupCard(vm, $"Department '{query}' not found.");
                }
                case "DIV":
                {
                    var teams = await _deptService.GetTeamsByDivisionAsync(query);
                    var vm = GroupHistoryItemViewModel.CreateDivision(query, teams, _adService, _deptService, _linkRouter);
                    return FromGroupCard(vm, $"No support teams configured for division '{query}'.");
                }
                default:
                    // Previously a silent no-op; surface it so a bad mode string is noticed
                    Log.Warn("QuickSearch", $"Unknown group search mode '{groupMode}'");
                    return new SearchOutcome(Error: $"Unknown group search mode '{groupMode}'.");
            }

            static SearchOutcome FromGroupCard(GroupHistoryItemViewModel vm, string notFound) =>
                vm.IsFound ? new SearchOutcome(Card: vm) : new SearchOutcome(Error: vm.ErrorMessage ?? notFound);
        }

        private async Task<SearchOutcome> SearchEntraAsync(string query, EntraViewModel.EntraSearchMode mode)
        {
            if (!await _authService.ValidateAuthenticationAsync(EntraService.RequiredDeviceScopes))
                return new SearchOutcome(NeedsEntraAuth: true);

            var rawData = await _searchService.SearchAsync(new SearchContextDTO(query, mode.ToString()), SearchTarget.Entra);

            if (mode == EntraViewModel.EntraSearchMode.User)
            {
                return rawData is EntraUserSearchResult { Exists: true } user
                    ? new SearchOutcome(Card: new EntraUserHistoryItemViewModel(query, user, _entraService, _linkRouter))
                    : new SearchOutcome(Error: (rawData as EntraUserSearchResult)?.ErrorMessage ?? $"User '{query}' was not found in Microsoft Entra ID.");
            }

            return rawData is EntraDeviceSearchResult { Exists: true } device
                ? new SearchOutcome(Card: new EntraHistoryItemViewModel(query, device, _entraService, _linkRouter))
                : new SearchOutcome(Error: (rawData as EntraDeviceSearchResult)?.ErrorMessage ?? $"Device '{query}' was not found in Microsoft Entra ID.");
        }

        private async Task SignInAndRetryEntraAsync()
        {
            if (IsAuthenticatingEntra) return;

            IsAuthenticatingEntra = true;
            SuppressDeactivateClose = true;
            ErrorMessage = null;

            // Overlay may be dismissed during sign-in (e.g. Esc): keep the token, but don't retry or
            // write state into whatever session is showing by the time sign-in returns.
            int session = _sessionId;

            try
            {
                string[] scopes = ["User.Read", .. EntraService.RequiredDeviceScopes];
                string token = await _authService.AcquireTokenInteractiveAsync(scopes);

                if (session != _sessionId) return;

                if (!string.IsNullOrWhiteSpace(token))
                {
                    RequiresEntraAuth = false;
                    string query = !string.IsNullOrWhiteSpace(_pendingEntraQuery) ? _pendingEntraQuery! : SearchText.Trim();
                    var mode = _pendingEntraMode ?? EntraViewModel.EntraSearchMode.User;

                    if (!string.IsNullOrWhiteSpace(query))
                    {
                        await RunTargetedSearchAsync(query, AppView.Entra, null, mode);
                    }
                }
                else
                {
                    RequiresEntraAuth = false;
                    ErrorMessage = "Microsoft Entra ID sign-in did not complete.";
                }
            }
            catch (OperationCanceledException)
            {
                Log.Info("QuickSearch", "Entra sign-in cancelled by user.");
            }
            catch (Exception ex)
            {
                Log.Error("QuickSearch", "Entra sign-in from QuickSearch failed.", ex);
                if (session == _sessionId)
                {
                    RequiresEntraAuth = false;
                    ErrorMessage = $"Entra sign-in failed: {ex.Message}";
                }
            }
            finally
            {
                // Always cleared: it means "an interactive prompt is open", which is app-wide, not per session
                IsAuthenticatingEntra = false;

                // Only the session that started sign-in may re-enable click-away and pull focus back;
                // a newer session already reset these and may have been dismissed on purpose.
                if (session == _sessionId)
                {
                    SuppressDeactivateClose = false;
                    ReactivateAction?.Invoke();
                }
            }
        }

        public async Task RouteLinkClickAsync(string url)
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                await _linkRouter.HandleLinkAsync(url);
            }
        }
    }
}
