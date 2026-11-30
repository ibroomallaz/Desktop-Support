using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using DSAMVVM.Core.Formatters;
using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Utilities;
using DSAMVVM.MVVM.Model.Entra;

namespace DSAMVVM.MVVM.ViewModel.Cards
{
    /// <summary>
    /// Represents a labeled attribute row inside an expanded Entra user card with optional monospace styling and copy command.
    /// </summary>
    public class EntraDetailField
    {
        public string Label { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;
        public bool IsMonospace { get; init; }
        public ICommand? CopyCommand { get; init; }
    }

    /// <summary>
    /// Division rollup pill derived from a user's MIM-DivisionRollup Entra group membership.
    /// </summary>
    public class EntraUserDivisionPill
    {
        public string Code { get; init; } = string.Empty;
        public string SourceGroup { get; init; } = string.Empty;
        public bool IsDirect { get; init; }
        public string TooltipText =>
            $"Division from Entra group: {SourceGroup} ({(IsDirect ? "Direct" : "Transitive")}) — click to open Division Support";
    }

    /// <summary>
    /// Expandable license SKU item shown inside the Licenses &amp; Service Plans section.
    /// </summary>
    public class EntraUserLicenseItemViewModel : ObservableObject
    {
        private bool _autoExpandedByFilter;

        public EntraUserLicenseInfo License { get; }
        public string SkuPartNumber => License.SkuPartNumber;
        public string SkuId => License.SkuId;
        public List<string> EnabledPlans => License.EnabledPlans;
        public List<string> DisabledPlans => License.DisabledPlans;
        public ObservableCollection<string> FilteredEnabledPlans { get; } = [];
        public string Summary => License.Summary;
        public bool HasEnabledPlans => License.EnabledPlans.Count > 0;
        public bool HasFilteredEnabledPlans => FilteredEnabledPlans.Count > 0;

        private bool _isExpanded;
        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (Set(ref _isExpanded, value) && !value)
                {
                    _autoExpandedByFilter = false;
                }
            }
        }

        public ICommand ToggleExpandCommand { get; }

        public EntraUserLicenseItemViewModel(EntraUserLicenseInfo license)
        {
            License = license ?? throw new ArgumentNullException(nameof(license));
            foreach (string plan in License.EnabledPlans)
            {
                FilteredEnabledPlans.Add(plan);
            }
            ToggleExpandCommand = new RelayCommand(_ => IsExpanded = !IsExpanded);
        }

        public bool MatchesFilter(string term)
        {
            if (string.IsNullOrEmpty(term)) return true;

            return SkuPartNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                   SkuId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                   EnabledPlans.Any(p => p.Contains(term, StringComparison.OrdinalIgnoreCase)) ||
                   DisabledPlans.Any(p => p.Contains(term, StringComparison.OrdinalIgnoreCase));
        }

        public void ApplyFilter(string term)
        {
            FilteredEnabledPlans.Clear();

            bool emptyOrSkuMatch = string.IsNullOrEmpty(term) ||
                                   SkuPartNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                                   SkuId.Contains(term, StringComparison.OrdinalIgnoreCase);

            if (emptyOrSkuMatch)
            {
                foreach (string plan in EnabledPlans)
                {
                    FilteredEnabledPlans.Add(plan);
                }

                if (string.IsNullOrEmpty(term) && _autoExpandedByFilter)
                {
                    _autoExpandedByFilter = false;
                    IsExpanded = false;
                }
            }
            else
            {
                foreach (string plan in EnabledPlans)
                {
                    if (plan.Contains(term, StringComparison.OrdinalIgnoreCase))
                    {
                        FilteredEnabledPlans.Add(plan);
                    }
                }

                if (FilteredEnabledPlans.Count > 0 && !IsExpanded)
                {
                    _autoExpandedByFilter = true;
                    IsExpanded = true;
                }
            }

            OnPropertyChanged(nameof(HasFilteredEnabledPlans));
        }
    }

    /// <summary>
    /// Selectable user match entry shown in the multi-record switcher when an Entra user query returns multiple hits.
    /// </summary>
    public class EntraUserRecordOption : ObservableObject
    {
        public EntraUserInfo User { get; }
        public string Label { get; }
        public string SubLabel { get; }

        private bool _isSelected;
        public bool IsSelected
        {
            get => _isSelected;
            set => Set(ref _isSelected, value);
        }

        /// <summary>
        /// Initializes a switcher option summarizing the user's UPN, role/department, group count, and account status.
        /// </summary>
        public EntraUserRecordOption(EntraUserInfo user, bool isSelected)
        {
            User = user;
            Label = !string.IsNullOrWhiteSpace(user.DisplayName) ? user.DisplayName : user.UserPrincipalName;
            string upn = !string.IsNullOrWhiteSpace(user.UserPrincipalName) ? user.UserPrincipalName : user.ObjectId;
            string role = !string.IsNullOrWhiteSpace(user.Department)
                ? user.Department
                : (!string.IsNullOrWhiteSpace(user.JobTitle) ? user.JobTitle : "User");
            string disabledTag = user.AccountEnabled == false ? " • Disabled" : string.Empty;
            SubLabel = $"{upn} • {role} • {user.Groups.Count} groups{disabledTag}";
            _isSelected = isSelected;
        }
    }

    /// <summary>
    /// Card view model displaying a Microsoft Entra ID user record, profile metadata, relationships,
    /// licenses, owned/registered devices, and group memberships.
    /// </summary>
    public class EntraUserHistoryItemViewModel : EntraCardItemBase
    {
        private readonly IEntraService _entraService;
        private readonly IDeepLinkRoutingService _linkRouter;

        // Result Set
        public ObservableCollection<EntraUserInfo> Users { get; } = [];
        public ObservableCollection<EntraUserRecordOption> UserOptions { get; } = [];
        public bool HasMultipleUsers => Users.Count > 1;
        public int MatchedUserCount => Users.Count;

        private bool _isUserSwitcherExpanded;
        public bool IsUserSwitcherExpanded
        {
            get => _isUserSwitcherExpanded;
            set => Set(ref _isUserSwitcherExpanded, value);
        }

        private bool _isFound;
        public bool IsFound
        {
            get => _isFound;
            private set { _isFound = value; OnPropertyChanged(); }
        }

        private string? _errorMessage;
        public string? ErrorMessage
        {
            get => _errorMessage;
            private set { _errorMessage = value; OnPropertyChanged(); }
        }

        private EntraUserInfo? _selectedUser;
        public EntraUserInfo? SelectedUser
        {
            get => _selectedUser;
            set
            {
                if (Equals(_selectedUser, value)) return;
                _selectedUser = value;
                SyncActiveUserState();
            }
        }

        // Primary Header & Badges
        public string DisplayName => !string.IsNullOrWhiteSpace(SelectedUser?.DisplayName) ? SelectedUser.DisplayName : Query;
        public string UserPrincipalName => SelectedUser?.UserPrincipalName ?? string.Empty;
        public string ObjectId => SelectedUser?.ObjectId ?? string.Empty;
        public string Mail => SelectedUser?.Mail ?? string.Empty;
        public string? NetId => ExtractNetId(SelectedUser);
        public bool HasNetId => !string.IsNullOrWhiteSpace(NetId);

        public ObservableCollection<EntraUserDivisionPill> DivisionPills { get; } = [];
        public bool HasDivision => DivisionPills.Count > 0;
        public bool IsEnabled => IsFound && SelectedUser?.AccountEnabled != false;
        public bool IsDisabled => IsFound && SelectedUser?.AccountEnabled == false;
        public bool IsOnPremSynced => SelectedUser?.OnPremisesSyncEnabled == true;
        public string SyncBadgeText => IsOnPremSynced ? "AD Synced" : "Cloud-Only";

        public string CollapsedSummaryText
        {
            get
            {
                if (!IsFound || SelectedUser == null) return "Not Found";
                var parts = new List<string>();
                if (!string.IsNullOrWhiteSpace(SelectedUser.UserPrincipalName)) parts.Add(SelectedUser.UserPrincipalName);
                if (!string.IsNullOrWhiteSpace(SelectedUser.Department)) parts.Add(SelectedUser.Department);
                parts.Add($"{TotalLicenseCount} licenses");
                parts.Add($"{TotalDeviceCount} devices");
                parts.Add($"{TotalGroupCount} groups");
                if (HasMultipleUsers) parts.Insert(0, $"{MatchedUserCount} records");
                return string.Join(" • ", parts);
            }
        }

        // Structured Key-Value Detail Sections (all non-empty Graph fields)
        public ObservableCollection<EntraDetailField> IdentityFields { get; } = [];
        public ObservableCollection<EntraDetailField> EmploymentFields { get; } = [];
        public ObservableCollection<EntraDetailField> SecurityFields { get; } = [];
        public ObservableCollection<EntraDetailField> OnPremFields { get; } = [];

        public bool HasIdentityFields => IdentityFields.Count > 0;
        public bool HasEmploymentFields => EmploymentFields.Count > 0;
        public bool HasSecurityFields => SecurityFields.Count > 0;
        public bool HasOnPremFields => OnPremFields.Count > 0;

        private bool _isIdentityExpanded = true;
        public bool IsIdentityExpanded
        {
            get => _isIdentityExpanded;
            set => Set(ref _isIdentityExpanded, value);
        }

        private bool _isSecurityExpanded = true;
        public bool IsSecurityExpanded
        {
            get => _isSecurityExpanded;
            set => Set(ref _isSecurityExpanded, value);
        }

        private bool _isEmploymentExpanded = true;
        public bool IsEmploymentExpanded
        {
            get => _isEmploymentExpanded;
            set => Set(ref _isEmploymentExpanded, value);
        }

        private bool _isOnPremExpanded = true;
        public bool IsOnPremExpanded
        {
            get => _isOnPremExpanded;
            set => Set(ref _isOnPremExpanded, value);
        }

        // Licenses & Plans + Filter State
        public ObservableCollection<EntraUserLicenseItemViewModel> Licenses { get; } = [];
        public ObservableCollection<EntraUserLicenseItemViewModel> FilteredLicenses { get; } = [];
        public ObservableCollection<string> AssignedPlans { get; } = [];
        public ObservableCollection<string> FilteredAssignedPlans { get; } = [];
        public int TotalLicenseCount => Licenses.Count;
        public int FilteredLicenseCount => FilteredLicenses.Count;
        public int AssignedPlanCount => AssignedPlans.Count;
        public int FilteredAssignedPlanCount => FilteredAssignedPlans.Count;
        public bool HasLicenses => Licenses.Count > 0;
        public bool HasFilteredLicenses => FilteredLicenses.Count > 0;
        public bool HasAssignedPlans => AssignedPlans.Count > 0;
        public bool HasFilteredAssignedPlans => FilteredAssignedPlans.Count > 0;
        public bool HasAnyLicenseData => HasLicenses || HasAssignedPlans;
        public bool HasFilteredLicenseData => HasFilteredLicenses || HasFilteredAssignedPlans;
        public string? LicenseLookupError => SelectedUser?.LicenseLookupError;
        public bool HasLicenseLookupError => !string.IsNullOrWhiteSpace(LicenseLookupError);

        private bool _isLicensesExpanded;
        public bool IsLicensesExpanded
        {
            get => _isLicensesExpanded;
            set => Set(ref _isLicensesExpanded, value);
        }

        private bool _isAssignedPlansExpanded;
        public bool IsAssignedPlansExpanded
        {
            get => _isAssignedPlansExpanded;
            set => Set(ref _isAssignedPlansExpanded, value);
        }

        private bool _isLicenseFilterOpen;
        public bool IsLicenseFilterOpen
        {
            get => _isLicenseFilterOpen;
            set { _isLicenseFilterOpen = value; OnPropertyChanged(); }
        }

        private string _licenseFilter = string.Empty;
        public string LicenseFilter
        {
            get => _licenseFilter;
            set
            {
                if (!Set(ref _licenseFilter, value)) return;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    IsLicensesExpanded = true;
                    IsLicenseFilterOpen = true;
                }
                ApplyLicenseFilter();
            }
        }

        // Owned & Registered Devices + Filter State
        public ObservableCollection<EntraUserDeviceRef> OwnedDevices { get; } = [];
        public ObservableCollection<EntraUserDeviceRef> RegisteredDevices { get; } = [];
        public ObservableCollection<EntraUserDeviceRef> FilteredOwnedDevices { get; } = [];
        public ObservableCollection<EntraUserDeviceRef> FilteredRegisteredDevices { get; } = [];
        public int OwnedDeviceCount => OwnedDevices.Count;
        public int RegisteredDeviceCount => RegisteredDevices.Count;
        public int TotalDeviceCount => OwnedDevices.Count + RegisteredDevices.Count;
        public int FilteredOwnedDeviceCount => FilteredOwnedDevices.Count;
        public int FilteredRegisteredDeviceCount => FilteredRegisteredDevices.Count;
        public int FilteredDeviceCount => FilteredOwnedDevices.Count + FilteredRegisteredDevices.Count;
        public bool HasOwnedDevices => OwnedDevices.Count > 0;
        public bool HasRegisteredDevices => RegisteredDevices.Count > 0;
        public bool HasAnyDevices => HasOwnedDevices || HasRegisteredDevices;
        public bool HasFilteredOwnedDevices => FilteredOwnedDevices.Count > 0;
        public bool HasFilteredRegisteredDevices => FilteredRegisteredDevices.Count > 0;
        public bool HasFilteredDevices => FilteredDeviceCount > 0;
        public string? OwnedDevicesLookupError => SelectedUser?.OwnedDevicesLookupError;
        public bool HasOwnedDevicesLookupError => !string.IsNullOrWhiteSpace(OwnedDevicesLookupError);
        public string? RegisteredDevicesLookupError => SelectedUser?.RegisteredDevicesLookupError;
        public bool HasRegisteredDevicesLookupError => !string.IsNullOrWhiteSpace(RegisteredDevicesLookupError);

        private bool _isDevicesExpanded;
        public bool IsDevicesExpanded
        {
            get => _isDevicesExpanded;
            set => Set(ref _isDevicesExpanded, value);
        }

        private bool _isOwnedDevicesExpanded;
        public bool IsOwnedDevicesExpanded
        {
            get => _isOwnedDevicesExpanded;
            set => Set(ref _isOwnedDevicesExpanded, value);
        }

        private bool _isRegisteredDevicesExpanded;
        public bool IsRegisteredDevicesExpanded
        {
            get => _isRegisteredDevicesExpanded;
            set => Set(ref _isRegisteredDevicesExpanded, value);
        }

        private bool _isDeviceFilterOpen;
        public bool IsDeviceFilterOpen
        {
            get => _isDeviceFilterOpen;
            set { _isDeviceFilterOpen = value; OnPropertyChanged(); }
        }

        private string _deviceFilter = string.Empty;
        public string DeviceFilter
        {
            get => _deviceFilter;
            set
            {
                if (!Set(ref _deviceFilter, value)) return;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    IsDevicesExpanded = true;
                    IsDeviceFilterOpen = true;
                    IsOwnedDevicesExpanded = true;
                    IsRegisteredDevicesExpanded = true;
                }
                ApplyDeviceFilter();
            }
        }

        // Groups + Filter State
        public List<EntraDeviceGroupInfo> AllGroups { get; } = [];
        public ObservableCollection<EntraDeviceGroupInfo> FilteredGroups { get; } = [];
        public int TotalGroupCount => AllGroups.Count;
        public int DirectGroupCount => AllGroups.Count(g => g.IsDirect);
        public int FilteredGroupCount => FilteredGroups.Count;
        public bool HasGroups => AllGroups.Count > 0;
        public bool HasFilteredGroups => FilteredGroups.Count > 0;
        public string? GroupLookupError => SelectedUser?.GroupLookupError;
        public bool HasGroupLookupError => !string.IsNullOrWhiteSpace(GroupLookupError);

        private bool _isGroupsExpanded;
        public bool IsGroupsExpanded
        {
            get => _isGroupsExpanded;
            set => Set(ref _isGroupsExpanded, value);
        }

        private bool _isGroupFilterOpen;
        public bool IsGroupFilterOpen
        {
            get => _isGroupFilterOpen;
            set { _isGroupFilterOpen = value; OnPropertyChanged(); }
        }

        private string _groupFilter = string.Empty;
        public string GroupFilter
        {
            get => _groupFilter;
            set
            {
                if (!Set(ref _groupFilter, value)) return;
                if (!string.IsNullOrWhiteSpace(value))
                {
                    IsGroupsExpanded = true;
                    IsGroupFilterOpen = true;
                }
                ApplyGroupFilter();
            }
        }

        private bool _showDirectOnly;
        public bool ShowDirectOnly
        {
            get => _showDirectOnly;
            set
            {
                if (!Set(ref _showDirectOnly, value)) return;
                OnPropertyChanged(nameof(DirectFilterButtonText));
                ApplyGroupFilter();
            }
        }
        public string DirectFilterButtonText => ShowDirectOnly ? "Direct Only" : "All Memberships";

        // Copy / Refresh State
        private bool _isCopied;
        public bool IsCopied { get => _isCopied; private set { _isCopied = value; OnPropertyChanged(); } }

        private bool _isSummaryCopied;
        public bool IsSummaryCopied { get => _isSummaryCopied; private set { _isSummaryCopied = value; OnPropertyChanged(); } }

        private bool _isRefreshing;
        public bool IsRefreshing { get => _isRefreshing; private set { _isRefreshing = value; OnPropertyChanged(); } }

        // Commands
        public ICommand ToggleUserSwitcherCommand { get; }
        public ICommand SelectUserCommand { get; }
        public ICommand ToggleIdentityExpandedCommand { get; }
        public ICommand ToggleSecurityExpandedCommand { get; }
        public ICommand ToggleEmploymentExpandedCommand { get; }
        public ICommand ToggleOnPremExpandedCommand { get; }
        public ICommand ToggleLicensesExpandedCommand { get; }
        public ICommand ToggleAssignedPlansExpandedCommand { get; }
        public ICommand ToggleLicenseFilterCommand { get; }
        public ICommand ClearLicenseFilterCommand { get; }
        public ICommand ToggleDevicesExpandedCommand { get; }
        public ICommand ToggleOwnedDevicesExpandedCommand { get; }
        public ICommand ToggleRegisteredDevicesExpandedCommand { get; }
        public ICommand ToggleDeviceFilterCommand { get; }
        public ICommand ClearDeviceFilterCommand { get; }
        public ICommand ToggleGroupsExpandedCommand { get; }
        public ICommand ToggleGroupFilterCommand { get; }
        public ICommand ClearGroupFilterCommand { get; }
        public ICommand ToggleDirectOnlyCommand { get; }
        public ICommand CopyPrimaryCommand { get; }
        public ICommand CopyTextCommand { get; }
        public ICommand CopySummaryCommand { get; }
        public ICommand RefreshCommand { get; }
        public ICommand LookupInAdCommand { get; }
        public ICommand NavigateDivisionSupportCommand { get; }
        public ICommand LookupDeviceInEntraCommand { get; }
        public ICommand LookupGroupInAdCommand { get; }

        /// <summary>
        /// Initializes a new Entra user card view model from the Graph search result and wires navigation/copy commands.
        /// </summary>
        public EntraUserHistoryItemViewModel(
            string query,
            EntraUserSearchResult? result,
            IEntraService entraService,
            IDeepLinkRoutingService linkRouter)
            : base(query)
        {
            _entraService = entraService ?? throw new ArgumentNullException(nameof(entraService));
            _linkRouter = linkRouter ?? throw new ArgumentNullException(nameof(linkRouter));

            ToggleUserSwitcherCommand = new RelayCommand(_ => IsUserSwitcherExpanded = !IsUserSwitcherExpanded);
            SelectUserCommand = new RelayCommand(param =>
            {
                if (param is EntraUserRecordOption option)
                {
                    SelectedUser = option.User;
                }
                else if (param is EntraUserInfo user)
                {
                    SelectedUser = user;
                }
            });
            ToggleIdentityExpandedCommand = new RelayCommand(_ => IsIdentityExpanded = !IsIdentityExpanded);
            ToggleSecurityExpandedCommand = new RelayCommand(_ => IsSecurityExpanded = !IsSecurityExpanded);
            ToggleEmploymentExpandedCommand = new RelayCommand(_ => IsEmploymentExpanded = !IsEmploymentExpanded);
            ToggleOnPremExpandedCommand = new RelayCommand(_ => IsOnPremExpanded = !IsOnPremExpanded);
            ToggleLicensesExpandedCommand = new RelayCommand(_ => IsLicensesExpanded = !IsLicensesExpanded);
            ToggleAssignedPlansExpandedCommand = new RelayCommand(_ => IsAssignedPlansExpanded = !IsAssignedPlansExpanded);
            ToggleLicenseFilterCommand = new RelayCommand(_ => IsLicenseFilterOpen = !IsLicenseFilterOpen);
            ClearLicenseFilterCommand = new RelayCommand(_ => LicenseFilter = string.Empty);
            ToggleDevicesExpandedCommand = new RelayCommand(_ => IsDevicesExpanded = !IsDevicesExpanded);
            ToggleOwnedDevicesExpandedCommand = new RelayCommand(_ => IsOwnedDevicesExpanded = !IsOwnedDevicesExpanded);
            ToggleRegisteredDevicesExpandedCommand = new RelayCommand(_ => IsRegisteredDevicesExpanded = !IsRegisteredDevicesExpanded);
            ToggleDeviceFilterCommand = new RelayCommand(_ => IsDeviceFilterOpen = !IsDeviceFilterOpen);
            ClearDeviceFilterCommand = new RelayCommand(_ => DeviceFilter = string.Empty);
            ToggleGroupsExpandedCommand = new RelayCommand(_ => IsGroupsExpanded = !IsGroupsExpanded);
            ToggleGroupFilterCommand = new RelayCommand(_ => IsGroupFilterOpen = !IsGroupFilterOpen);
            ClearGroupFilterCommand = new RelayCommand(_ => GroupFilter = string.Empty);
            ToggleDirectOnlyCommand = new RelayCommand(_ => ShowDirectOnly = !ShowDirectOnly);

            CopyPrimaryCommand = new RelayCommand(_ => CopyPrimaryIdentity());
            CopyTextCommand = new RelayCommand(param =>
            {
                if (param is string text && !string.IsNullOrWhiteSpace(text))
                {
                    CopyValue(text);
                }
            });
            CopySummaryCommand = new RelayCommand(_ => CopySummary());
            RefreshCommand = new RelayCommand(async _ => await RefreshAsync());
            LookupInAdCommand = new RelayCommand(_ =>
            {
                if (!string.IsNullOrWhiteSpace(NetId))
                {
                    _linkRouter.RequestNavigation("user", NetId);
                }
            });
            NavigateDivisionSupportCommand = new RelayCommand(param =>
            {
                string? code = param switch
                {
                    EntraUserDivisionPill pill => pill.Code,
                    string s => s,
                    _ => DivisionPills.FirstOrDefault()?.Code
                };
                if (!string.IsNullOrWhiteSpace(code))
                {
                    _linkRouter.RequestNavigation("group/division", code);
                }
            });
            LookupDeviceInEntraCommand = new RelayCommand(param =>
            {
                if (param is EntraUserDeviceRef dev)
                {
                    string target = !string.IsNullOrWhiteSpace(dev.DisplayName)
                        ? dev.DisplayName
                        : dev.ObjectId;
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        _linkRouter.RequestNavigation("entra/device", target);
                    }
                }
            });
            LookupGroupInAdCommand = new RelayCommand(param =>
            {
                if (param is EntraDeviceGroupInfo group && group.IsSyncedFromOnPrem && !string.IsNullOrWhiteSpace(group.DisplayName))
                {
                    _linkRouter.RequestNavigation("group", $"members/{group.DisplayName}");
                }
            });

            ApplySearchResult(result);
        }

        private void ApplySearchResult(EntraUserSearchResult? result)
        {
            Users.Clear();
            UserOptions.Clear();

            if (result is { Exists: true, Users.Count: > 0 })
            {
                IsFound = true;
                ErrorMessage = null;
                foreach (var user in result.Users)
                {
                    Users.Add(user);
                }
                _selectedUser = Users[0];
                foreach (var user in Users)
                {
                    UserOptions.Add(new EntraUserRecordOption(user, ReferenceEquals(user, _selectedUser)));
                }
            }
            else
            {
                IsFound = false;
                ErrorMessage = result?.ErrorMessage ?? $"No Entra user found matching '{Query}'.";
                _selectedUser = null;
            }

            OnPropertyChanged(nameof(HasMultipleUsers));
            OnPropertyChanged(nameof(MatchedUserCount));
            SyncActiveUserState();
        }

        private void SyncActiveUserState()
        {
            foreach (var option in UserOptions)
            {
                option.IsSelected = ReferenceEquals(option.User, SelectedUser);
            }

            IdentityFields.Clear();
            EmploymentFields.Clear();
            SecurityFields.Clear();
            OnPremFields.Clear();
            DivisionPills.Clear();
            Licenses.Clear();
            AssignedPlans.Clear();
            OwnedDevices.Clear();
            RegisteredDevices.Clear();
            AllGroups.Clear();

            if (SelectedUser is { } u)
            {
                PopulateDetailSections(u);

                foreach (var lic in u.Licenses) Licenses.Add(new EntraUserLicenseItemViewModel(lic));
                foreach (var plan in u.AssignedPlans) AssignedPlans.Add(plan);
                foreach (var d in u.OwnedDevices) OwnedDevices.Add(d);
                foreach (var d in u.RegisteredDevices) RegisteredDevices.Add(d);
                AllGroups.AddRange(u.Groups);
                foreach (var pill in ExtractDivisionPillsFromGroups(AllGroups))
                {
                    DivisionPills.Add(pill);
                }
            }

            OnPropertyChanged(nameof(SelectedUser));
            OnPropertyChanged(nameof(DisplayName));
            OnPropertyChanged(nameof(UserPrincipalName));
            OnPropertyChanged(nameof(ObjectId));
            OnPropertyChanged(nameof(Mail));
            OnPropertyChanged(nameof(NetId));
            OnPropertyChanged(nameof(HasNetId));
            OnPropertyChanged(nameof(HasDivision));
            OnPropertyChanged(nameof(IsEnabled));
            OnPropertyChanged(nameof(IsDisabled));
            OnPropertyChanged(nameof(IsOnPremSynced));
            OnPropertyChanged(nameof(SyncBadgeText));
            OnPropertyChanged(nameof(CollapsedSummaryText));

            OnPropertyChanged(nameof(HasIdentityFields));
            OnPropertyChanged(nameof(HasEmploymentFields));
            OnPropertyChanged(nameof(HasSecurityFields));
            OnPropertyChanged(nameof(HasOnPremFields));

            OnPropertyChanged(nameof(TotalLicenseCount));
            OnPropertyChanged(nameof(AssignedPlanCount));
            OnPropertyChanged(nameof(HasLicenses));
            OnPropertyChanged(nameof(HasAssignedPlans));
            OnPropertyChanged(nameof(HasAnyLicenseData));
            OnPropertyChanged(nameof(LicenseLookupError));
            OnPropertyChanged(nameof(HasLicenseLookupError));

            OnPropertyChanged(nameof(OwnedDeviceCount));
            OnPropertyChanged(nameof(RegisteredDeviceCount));
            OnPropertyChanged(nameof(TotalDeviceCount));
            OnPropertyChanged(nameof(HasOwnedDevices));
            OnPropertyChanged(nameof(HasRegisteredDevices));
            OnPropertyChanged(nameof(HasAnyDevices));
            OnPropertyChanged(nameof(OwnedDevicesLookupError));
            OnPropertyChanged(nameof(HasOwnedDevicesLookupError));
            OnPropertyChanged(nameof(RegisteredDevicesLookupError));
            OnPropertyChanged(nameof(HasRegisteredDevicesLookupError));

            OnPropertyChanged(nameof(TotalGroupCount));
            OnPropertyChanged(nameof(DirectGroupCount));
            OnPropertyChanged(nameof(HasGroups));
            OnPropertyChanged(nameof(GroupLookupError));
            OnPropertyChanged(nameof(HasGroupLookupError));

            ApplyLicenseFilter();
            ApplyDeviceFilter();
            ApplyGroupFilter();
        }

        /// <summary>
        /// Projects non-empty Graph user fields into grouped UI key-value collections.
        /// </summary>
        private void PopulateDetailSections(EntraUserInfo u)
        {
            // 1. Identity & Account
            AddField(IdentityFields, "Object ID", u.ObjectId, mono: true);
            AddField(IdentityFields, "Mail Nickname", u.MailNickname);
            AddField(IdentityFields, "Given / Surname", FormatGivenSurname(u.GivenName, u.Surname));
            AddField(IdentityFields, "Creation Type", u.CreationType);
            AddField(IdentityFields, "External User State", u.ExternalUserState);
            if (u.ExternalUserStateChangeDateTime.HasValue)
                AddField(IdentityFields, "External State Changed", FormatTimestamp(u.ExternalUserStateChangeDateTime));
            AddField(IdentityFields, "Account Enabled", u.AccountEnabled switch { true => "Yes", false => "No", null => null });
            AddField(IdentityFields, "Preferred Language", u.PreferredLanguage);
            if (u.ShowInAddressList.HasValue)
                AddField(IdentityFields, "Show in Address List", u.ShowInAddressList.Value ? "Yes" : "No");
            if (u.IsResourceAccount.HasValue)
                AddField(IdentityFields, "Resource Account", u.IsResourceAccount.Value ? "Yes" : "No");

            // 2. Employment & Organization
            AddField(EmploymentFields, "Job Title", u.JobTitle);
            AddField(EmploymentFields, "Department", u.Department);
            AddField(EmploymentFields, "Company Name", u.CompanyName);
            AddField(EmploymentFields, "Office Location", u.OfficeLocation);
            AddField(EmploymentFields, "Org Division", u.OrgDivision);
            AddField(EmploymentFields, "Org Cost Center", u.OrgCostCenter);
            AddField(EmploymentFields, "Employee ID", u.EmployeeId, mono: true);
            if (u.EmployeeHireDate.HasValue)
                AddField(EmploymentFields, "Employee Hire Date", FormatTimestamp(u.EmployeeHireDate));
            if (u.EmployeeLeaveDateTime.HasValue)
                AddField(EmploymentFields, "Employee Leave Date", FormatTimestamp(u.EmployeeLeaveDateTime));

            // 3. Security & Passwords
            if (u.LastPasswordChangeDateTime.HasValue)
                AddField(SecurityFields, "Last Password Change", FormatTimestamp(u.LastPasswordChangeDateTime));

            // 4. On-Premises AD Sync & Extensions
            AddField(OnPremFields, "Sync Enabled", u.OnPremisesSyncEnabled switch
            {
                true => "Yes (Synced from On-Prem AD)",
                false => "No",
                null => "Cloud-Only / Not Set"
            });
            AddField(OnPremFields, "SAM Account Name", u.OnPremisesSamAccountName, mono: true);
            AddField(OnPremFields, "Domain Name", u.OnPremisesDomainName);
            foreach (var ext in u.ExtensionAttributes)
            {
                AddField(OnPremFields, ext.Name, ext.Value, mono: true);
            }
            if (u.ProvisioningErrors.Count > 0)
            {
                AddField(OnPremFields, "Provisioning Errors", string.Join("\n", u.ProvisioningErrors));
            }
        }

        private void AddField(ICollection<EntraDetailField> target, string label, string? value, bool mono = false)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            target.Add(new EntraDetailField
            {
                Label = label,
                Value = value.Trim(),
                IsMonospace = mono,
                CopyCommand = CopyTextCommand
            });
        }

        private static string? FormatGivenSurname(string? given, string? surname)
        {
            if (string.IsNullOrWhiteSpace(given) && string.IsNullOrWhiteSpace(surname)) return null;
            return $"{given} {surname}".Trim();
        }

        private static List<EntraUserDivisionPill> ExtractDivisionPillsFromGroups(IEnumerable<EntraDeviceGroupInfo> groups)
        {
            var ordered = groups
                .Where(g => !string.IsNullOrWhiteSpace(g.DisplayName) &&
                            g.DisplayName.Contains("MIM-DivisionRollup", StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(g => g.IsDirect)
                .ThenBy(g => g.DisplayName, StringComparer.OrdinalIgnoreCase);

            var seenCodes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var pills = new List<EntraUserDivisionPill>();

            foreach (var group in ordered)
            {
                string name = group.DisplayName.Trim();
                int idx = name.IndexOf("MIM-DivisionRollup", StringComparison.OrdinalIgnoreCase);
                string? code = null;

                if (idx >= 4)
                {
                    string prefix = name[..idx].Trim().TrimEnd('-', '_');
                    string[] segments = prefix.Split(['-', '_'], StringSplitOptions.RemoveEmptyEntries);
                    code = segments
                        .FirstOrDefault(s => s.Length == 4 && s.All(char.IsLetterOrDigit))
                        ?.ToUpperInvariant();

                    if (string.IsNullOrWhiteSpace(code) && prefix.Length >= 4 && prefix[..4].All(char.IsLetterOrDigit))
                    {
                        code = prefix[..4].ToUpperInvariant();
                    }
                }

                if (string.IsNullOrWhiteSpace(code) && name.Length >= 4 && name[..4].All(char.IsLetterOrDigit))
                {
                    code = name[..4].ToUpperInvariant();
                }

                if (!string.IsNullOrWhiteSpace(code) && seenCodes.Add(code))
                {
                    pills.Add(new EntraUserDivisionPill
                    {
                        Code = code,
                        SourceGroup = name,
                        IsDirect = group.IsDirect
                    });
                }
            }

            return pills;
        }

        private void ApplyLicenseFilter()
        {
            FilteredLicenses.Clear();
            FilteredAssignedPlans.Clear();
            string term = LicenseFilter.Trim();

            foreach (var lic in Licenses)
            {
                if (lic.MatchesFilter(term))
                {
                    lic.ApplyFilter(term);
                    FilteredLicenses.Add(lic);
                }
            }

            foreach (string plan in AssignedPlans)
            {
                if (string.IsNullOrEmpty(term) || plan.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    FilteredAssignedPlans.Add(plan);
                }
            }

            OnPropertyChanged(nameof(FilteredLicenseCount));
            OnPropertyChanged(nameof(HasFilteredLicenses));
            OnPropertyChanged(nameof(FilteredAssignedPlanCount));
            OnPropertyChanged(nameof(HasFilteredAssignedPlans));
            OnPropertyChanged(nameof(HasFilteredLicenseData));
        }

        private void ApplyDeviceFilter()
        {
            FilteredOwnedDevices.Clear();
            FilteredRegisteredDevices.Clear();
            string term = DeviceFilter.Trim();

            foreach (var d in OwnedDevices)
            {
                if (MatchesDeviceFilter(d, term))
                {
                    FilteredOwnedDevices.Add(d);
                }
            }

            foreach (var d in RegisteredDevices)
            {
                if (MatchesDeviceFilter(d, term))
                {
                    FilteredRegisteredDevices.Add(d);
                }
            }

            OnPropertyChanged(nameof(FilteredOwnedDeviceCount));
            OnPropertyChanged(nameof(FilteredRegisteredDeviceCount));
            OnPropertyChanged(nameof(FilteredDeviceCount));
            OnPropertyChanged(nameof(HasFilteredOwnedDevices));
            OnPropertyChanged(nameof(HasFilteredRegisteredDevices));
            OnPropertyChanged(nameof(HasFilteredDevices));
        }

        private static bool MatchesDeviceFilter(EntraUserDeviceRef d, string term)
        {
            if (string.IsNullOrEmpty(term)) return true;

            return d.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                   (d.OperatingSystem?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                   (d.OperatingSystemVersion?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) ||
                   d.JoinTypeDisplay.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                   d.DeviceId.Contains(term, StringComparison.OrdinalIgnoreCase) ||
                   d.ObjectId.Contains(term, StringComparison.OrdinalIgnoreCase);
        }

        private void ApplyGroupFilter()
        {
            FilteredGroups.Clear();
            string term = GroupFilter.Trim();

            foreach (var g in AllGroups)
            {
                if (ShowDirectOnly && !g.IsDirect) continue;
                if (!string.IsNullOrEmpty(term) &&
                    !g.DisplayName.Contains(term, StringComparison.OrdinalIgnoreCase) &&
                    !(g.Description?.Contains(term, StringComparison.OrdinalIgnoreCase) ?? false) &&
                    !g.ObjectId.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                FilteredGroups.Add(g);
            }

            OnPropertyChanged(nameof(FilteredGroupCount));
            OnPropertyChanged(nameof(HasFilteredGroups));
        }

        private void CopyPrimaryIdentity()
        {
            string value = !string.IsNullOrWhiteSpace(UserPrincipalName) ? UserPrincipalName : DisplayName;
            if (string.IsNullOrWhiteSpace(value)) return;
            try
            {
                Clipboard.SetDataObject(value);
                IsCopied = true;
                _ = Task.Delay(1500).ContinueWith(_ => UiNotify.RunOnUiAsync(() => IsCopied = false));
            }
            catch { /* Clipboard access can fail if occupied */ }
        }

        private static void CopyValue(string value)
        {
            try
            {
                Clipboard.SetDataObject(value);
                UiNotify.Info($"Copied '{value}' to clipboard.", showStatusBar: true);
            }
            catch { /* ignored */ }
        }

        /// <summary>
        /// Copies a full formatted Entra user dump to the clipboard.
        /// </summary>
        public void CopySummary()
        {
            try
            {
                var builder = EntraCardClipboardHelper.BuildUserSummary(this);
                if (!builder.CopyToClipboard()) return;
                IsSummaryCopied = true;
                UiNotify.Success($"Copied Entra user dump for '{DisplayName}' to clipboard.", showStatusBar: true);
                _ = Task.Delay(1500).ContinueWith(_ => UiNotify.RunOnUiAsync(() => IsSummaryCopied = false));
            }
            catch (Exception ex)
            {
                Log.Warn("EntraUserHistoryItem", $"Failed to copy summary for '{DisplayName}': {ex.Message}");
                UiNotify.Warn($"Could not copy summary: {ex.Message}");
            }
        }

        private async Task RefreshAsync()
        {
            if (IsRefreshing || string.IsNullOrWhiteSpace(Query)) return;
            try
            {
                IsRefreshing = true;
                string? previouslySelectedObjectId = SelectedUser?.ObjectId;
                var updated = await _entraService.SearchUsersAsync(Query);
                ApplySearchResult(updated);

                if (!string.IsNullOrWhiteSpace(previouslySelectedObjectId))
                {
                    var match = Users.FirstOrDefault(u => string.Equals(u.ObjectId, previouslySelectedObjectId, StringComparison.OrdinalIgnoreCase));
                    if (match != null)
                    {
                        SelectedUser = match;
                    }
                }

                TouchTimestamp();
            }
            catch (Exception ex)
            {
                Log.Error("EntraUserHistoryItem", $"Failed to refresh Entra user '{Query}'", ex);
            }
            finally
            {
                IsRefreshing = false;
            }
        }

        private static string? ExtractNetId(EntraUserInfo? user)
        {
            if (user == null) return null;
            if (!string.IsNullOrWhiteSpace(user.OnPremisesSamAccountName))
            {
                return user.OnPremisesSamAccountName.Trim();
            }

            string? source = !string.IsNullOrWhiteSpace(user.UserPrincipalName)
                ? user.UserPrincipalName
                : user.Mail;
            if (string.IsNullOrWhiteSpace(source)) return null;
            int atIndex = source.IndexOf('@');
            return atIndex > 0 ? source[..atIndex] : source;
        }
    }
}
