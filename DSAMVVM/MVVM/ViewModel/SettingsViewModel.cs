using DSAMVVM.Core.Models;
using DSAMVVM.Core.Enums;
using DSAMVVM.Core.Logging;
using DSAMVVM.Core.Utilities;
using DSAMVVM.MVVM.Model;
using DSAMVVM.MVVM.Model.Config;
using DSAMVVM.MVVM.Model.Config.UI;
using DSAMVVM.MVVM.View.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;
using SharpHook.Data;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Input;

namespace DSAMVVM.MVVM.ViewModel
{
    public class SettingsCategoryItem
    {
        public SettingsCategory Category { get; init; }
        public string Title { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public string Glyph { get; init; } = string.Empty;

        public override string ToString() => Title;
    }

    public class ModifierKeyOption
    {
        public KeyCode Key { get; init; }
        public string DisplayName { get; init; } = string.Empty;

        public override string ToString() => DisplayName;
    }

    public class TypographyPresetOption
    {
        public string DisplayName { get; init; } = string.Empty;
        public double? TargetSize { get; init; }
        public bool IsCustom { get; init; }

        public override string ToString() => DisplayName;
    }

    public class SettingsViewModel : ObservableObject
    {
        private readonly ISettingsService _settingsSvc;
        private readonly IOutputTextSettingsProvider? _notifier;
        private readonly ISearchService? _searchSvc;
        private readonly IFileDialogService? _fileDialogs;

        // Set while Apply broadcasts SettingsChanged so this VM doesn't reload over its own status message.
        private bool _suppressSelfReload;

        private AppSettings _settings;

        // --- Navigation / Categories ---
        private readonly List<SettingsCategoryItem> _baseCategories =
        [
            new SettingsCategoryItem
            {
                Category = SettingsCategory.Appearance,
                Title = "Appearance & Interface",
                Description = "Search text sizes, per-tab overrides, sidebar navigation, system tray options, ServiceMeow mascot, and history limit.",
                Glyph = Glyphs.Appearance
            },
            new SettingsCategoryItem
            {
                Category = SettingsCategory.QuickSearch,
                Title = "Quick Search (Overlay)",
                Description = "Global double-tap hotkey overlay and activation threshold speed.",
                Glyph = Glyphs.QuickSearch
            },
            new SettingsCategoryItem
            {
                Category = SettingsCategory.DataAndLinks,
                Title = "Data & Links",
                Description = "Data source locations (Departments & Links), links start mode, and quick shortcuts.",
                Glyph = Glyphs.DataAndLinks
            },
            new SettingsCategoryItem
            {
                Category = SettingsCategory.SystemAndMaintenance,
                Title = "System & Maintenance",
                Description = "Application update channels, diagnostic logs, settings backup (export/import), and factory reset.",
                Glyph = Glyphs.Maintenance
            }
        ];

        private readonly SettingsCategoryItem _devCategory = new()
        {
            Category = SettingsCategory.Developer,
            Title = "Developer Settings",
            Description = "Session-only debugging flags, test update feed, and quick diagnostic tools.",
            Glyph = Glyphs.Developer
        };

        public ObservableCollection<SettingsCategoryItem> Categories { get; } = [];

        private bool _isDevModeEnabled;
        public bool IsDevModeEnabled
        {
            get => _isDevModeEnabled;
            set
            {
                if (Set(ref _isDevModeEnabled, value))
                {
                    SyncCategories();
                }
            }
        }

        private SettingsCategoryItem _selectedCategory;
        public SettingsCategoryItem SelectedCategory
        {
            get => _selectedCategory;
            set
            {
                if (!Set(ref _selectedCategory, value)) return;
                OnPropertyChanged(nameof(IsAppearanceSelected));
                OnPropertyChanged(nameof(IsQuickSearchSelected));
                OnPropertyChanged(nameof(IsDataAndLinksSelected));
                OnPropertyChanged(nameof(IsSystemAndMaintenanceSelected));
                OnPropertyChanged(nameof(IsDeveloperSelected));
            }
        }

        public bool IsAppearanceSelected => SelectedCategory.Category == SettingsCategory.Appearance;
        public bool IsQuickSearchSelected => SelectedCategory.Category == SettingsCategory.QuickSearch;
        public bool IsDataAndLinksSelected => SelectedCategory.Category == SettingsCategory.DataAndLinks;
        public bool IsSystemAndMaintenanceSelected => SelectedCategory.Category == SettingsCategory.SystemAndMaintenance;
        public bool IsDeveloperSelected => SelectedCategory?.Category == SettingsCategory.Developer;

        public void SelectCategory(SettingsCategory category)
        {
            var match = Categories.FirstOrDefault(x => x.Category == category);
            if (match != null)
            {
                SelectedCategory = match;
            }
        }

        public string? PendingAnchor { get; set; }

        public event Action<string>? ScrollToAnchorRequested;

        public void RequestScrollToAnchor(string anchor)
        {
            PendingAnchor = anchor;
            ScrollToAnchorRequested?.Invoke(anchor);
        }

        public void SelectCategoryAndAnchor(SettingsCategory category, string? anchor = null)
        {
            RefreshFromSettings();
            SelectCategory(category);
            if (!string.IsNullOrWhiteSpace(anchor))
            {
                RequestScrollToAnchor(anchor);
            }
        }

        public void RefreshFromSettings()
        {
            if (HasUnsavedChanges) return;
            _settings = App.Settings;
            LoadValuesFromSettings();
        }

        // --- State Flags ---
        private bool _hasUnsavedChanges;
        public bool HasUnsavedChanges
        {
            get => _hasUnsavedChanges;
            set => Set(ref _hasUnsavedChanges, value);
        }

        private string _statusMessage = "Settings are up to date.";
        public string StatusMessage
        {
            get => _statusMessage;
            set => Set(ref _statusMessage, value);
        }

        // --- Commands ---
        public ICommand ApplyCommand { get; }
        public ICommand OpenLogsCommand { get; }
        public ICommand BrowseDeptCommand { get; }
        public ICommand BrowseLinksCommand { get; }
        public ICommand DiscardCommand { get; }
        public ICommand ResetDefaultsCommand { get; }
        public ICommand ExportSettingsCommand { get; }
        public ICommand ImportSettingsCommand { get; }
        public ICommand SetPresetSizeCommand { get; }

        // --- Shortcut Commands ---
        public ICommand AddCustomShortcutCommand { get; }
        public ICommand RemoveShortcutCommand { get; }
        public ICommand MoveShortcutUpCommand { get; }
        public ICommand MoveShortcutDownCommand { get; }
        public ICommand ResetShortcutsCommand { get; }
        public ICommand ResetWindowSizeCommand { get; }

        // --- Developer Diagnostic Commands ---
        public ICommand TriggerTestInfoCommand { get; }
        public ICommand TriggerTestWarningCommand { get; }
        public ICommand TriggerTestStickyWarningCommand { get; }
        public ICommand TriggerTestStickyErrorCommand { get; }
        public ICommand ClearStatusBarCommand { get; }

        // --- Collections ---
        public IReadOnlyList<AppLogLevel> LogLevels { get; } =
            [AppLogLevel.Off, AppLogLevel.Debug, AppLogLevel.Info, AppLogLevel.Warn, AppLogLevel.Error];

        public IReadOnlyList<int> RetentionOptions { get; } =
            [7, 14, 30, 90, 180, 365, -1];

        public IReadOnlyList<ModifierKeyOption> ModifierKeyOptions { get; } =
        [
            new ModifierKeyOption { Key = KeyCode.VcLeftControl, DisplayName = "Left Control" },
            new ModifierKeyOption { Key = KeyCode.VcRightControl, DisplayName = "Right Control" },
            new ModifierKeyOption { Key = KeyCode.VcLeftAlt, DisplayName = "Left Alt" },
            new ModifierKeyOption { Key = KeyCode.VcRightAlt, DisplayName = "Right Alt" },
            new ModifierKeyOption { Key = KeyCode.VcLeftShift, DisplayName = "Left Shift" },
            new ModifierKeyOption { Key = KeyCode.VcRightShift, DisplayName = "Right Shift" }
        ];

        public List<int> HistorySizeOptions { get; } = [0, 5, 10, 15, 20, 25];

        public IReadOnlyList<TypographyPresetOption> TypographyPresets { get; } =
        [
            new TypographyPresetOption { DisplayName = "Compact (10 pt)", TargetSize = 10.0 },
            new TypographyPresetOption { DisplayName = "Standard (12 pt — Default)", TargetSize = 12.0 },
            new TypographyPresetOption { DisplayName = "Comfortable (13.5 pt)", TargetSize = 13.5 },
            new TypographyPresetOption { DisplayName = "Large (15 pt)", TargetSize = 15.0 },
            new TypographyPresetOption { DisplayName = "Custom...", TargetSize = null, IsCustom = true }
        ];

        public ObservableCollection<string> DataSourceOptions { get; } = ["Web", "File"];

        // --- Shortcuts Options & State ---
        public ObservableCollection<HomeShortcutItem> Shortcuts { get; } = [];
        public IReadOnlyList<ShortcutGlyphOption> AvailableGlyphs => ShortcutGlyphs.Options;
        public IReadOnlyList<string> AvailableColorPresets => ShortcutColorPresets.Presets;
        public bool CanAddShortcut => Shortcuts.Count < HomeShortcutsSettings.MaxShortcuts;

        private string _newShortcutTitle = string.Empty;
        public string NewShortcutTitle
        {
            get => _newShortcutTitle;
            set => Set(ref _newShortcutTitle, value);
        }

        private string _newShortcutDescription = string.Empty;
        public string NewShortcutDescription
        {
            get => _newShortcutDescription;
            set => Set(ref _newShortcutDescription, value);
        }

        private string _newShortcutTarget = string.Empty;
        public string NewShortcutTarget
        {
            get => _newShortcutTarget;
            set => Set(ref _newShortcutTarget, value);
        }

        private string _newShortcutGlyph = Glyphs.Links;
        public string NewShortcutGlyph
        {
            get => _newShortcutGlyph;
            set => Set(ref _newShortcutGlyph, value);
        }

        private string _newShortcutColor = "Blue";
        public string NewShortcutColor
        {
            get => _newShortcutColor;
            set => Set(ref _newShortcutColor, value);
        }

        // --- Exposed Sub-Settings ---
        // These point directly into the _settings object
        public LinksUiSettings LinksSettings => _settings.Ui.Links;
        public SearchSettings SearchSettings => _settings.Ui.Search;
        public TrayUiSettings TraySettings => _settings.Ui.Tray;
        public ServiceMeowUiSettings ServiceMeowSettings => _settings.Ui.ServiceMeow;

        // --- UI State Properties ---
        private double _defaultFontSize;
        public double DefaultFontSize
        {
            get => _defaultFontSize;
            set
            {
                var v = UiLimits.ClampFontSize(value);
                if (!Set(ref _defaultFontSize, v)) return;
                if (!UsePerViewOverride) SyncPerViewToDefault();
                if (_selectedUnifiedPreset is not { IsCustom: true })
                {
                    SyncPresetToSize(v, p => _selectedUnifiedPreset = p, nameof(SelectedUnifiedPreset), nameof(IsUnifiedCustomSelected));
                }
                SetModified();
            }
        }

        private TypographyPresetOption? _selectedUnifiedPreset;
        public TypographyPresetOption? SelectedUnifiedPreset
        {
            get => _selectedUnifiedPreset;
            set
            {
                if (!Set(ref _selectedUnifiedPreset, value) || value == null) return;
                if (value.TargetSize.HasValue)
                {
                    DefaultFontSize = value.TargetSize.Value;
                }
                OnPropertyChanged(nameof(IsUnifiedCustomSelected));
                SetModified();
            }
        }
        public bool IsUnifiedCustomSelected => SelectedUnifiedPreset?.IsCustom == true;

        private bool _usePerViewOverride;
        public bool UsePerViewOverride
        {
            get => _usePerViewOverride;
            set
            {
                if (Set(ref _usePerViewOverride, value))
                {
                    if (!value) SyncPerViewToDefault();
                    SetModified();
                }
            }
        }

        private double _userFontSize, _computerFontSize, _groupFontSize, _entraFontSize;
        public double UserFontSize
        {
            get => _userFontSize;
            set
            {
                if (!Set(ref _userFontSize, UiLimits.ClampFontSize(value))) return;
                if (_selectedUserPreset is not { IsCustom: true })
                {
                    SyncPresetToSize(value, p => _selectedUserPreset = p, nameof(SelectedUserPreset), nameof(IsUserCustomSelected));
                }
                SetModified();
            }
        }
        public double ComputerFontSize
        {
            get => _computerFontSize;
            set
            {
                if (!Set(ref _computerFontSize, UiLimits.ClampFontSize(value))) return;
                if (_selectedComputerPreset is not { IsCustom: true })
                {
                    SyncPresetToSize(value, p => _selectedComputerPreset = p, nameof(SelectedComputerPreset), nameof(IsComputerCustomSelected));
                }
                SetModified();
            }
        }
        public double GroupFontSize
        {
            get => _groupFontSize;
            set
            {
                if (!Set(ref _groupFontSize, UiLimits.ClampFontSize(value))) return;
                if (_selectedGroupPreset is not { IsCustom: true })
                {
                    SyncPresetToSize(value, p => _selectedGroupPreset = p, nameof(SelectedGroupPreset), nameof(IsGroupCustomSelected));
                }
                SetModified();
            }
        }
        public double EntraFontSize
        {
            get => _entraFontSize;
            set
            {
                if (!Set(ref _entraFontSize, UiLimits.ClampFontSize(value))) return;
                if (_selectedEntraPreset is not { IsCustom: true })
                {
                    SyncPresetToSize(value, p => _selectedEntraPreset = p, nameof(SelectedEntraPreset), nameof(IsEntraCustomSelected));
                }
                SetModified();
            }
        }

        private TypographyPresetOption? _selectedUserPreset;
        public TypographyPresetOption? SelectedUserPreset
        {
            get => _selectedUserPreset;
            set
            {
                if (!Set(ref _selectedUserPreset, value) || value == null) return;
                if (value.TargetSize.HasValue) UserFontSize = value.TargetSize.Value;
                OnPropertyChanged(nameof(IsUserCustomSelected));
                SetModified();
            }
        }
        public bool IsUserCustomSelected => SelectedUserPreset?.IsCustom == true;

        private TypographyPresetOption? _selectedComputerPreset;
        public TypographyPresetOption? SelectedComputerPreset
        {
            get => _selectedComputerPreset;
            set
            {
                if (!Set(ref _selectedComputerPreset, value) || value == null) return;
                if (value.TargetSize.HasValue) ComputerFontSize = value.TargetSize.Value;
                OnPropertyChanged(nameof(IsComputerCustomSelected));
                SetModified();
            }
        }
        public bool IsComputerCustomSelected => SelectedComputerPreset?.IsCustom == true;

        private TypographyPresetOption? _selectedGroupPreset;
        public TypographyPresetOption? SelectedGroupPreset
        {
            get => _selectedGroupPreset;
            set
            {
                if (!Set(ref _selectedGroupPreset, value) || value == null) return;
                if (value.TargetSize.HasValue) GroupFontSize = value.TargetSize.Value;
                OnPropertyChanged(nameof(IsGroupCustomSelected));
                SetModified();
            }
        }
        public bool IsGroupCustomSelected => SelectedGroupPreset?.IsCustom == true;

        private TypographyPresetOption? _selectedEntraPreset;
        public TypographyPresetOption? SelectedEntraPreset
        {
            get => _selectedEntraPreset;
            set
            {
                if (!Set(ref _selectedEntraPreset, value) || value == null) return;
                if (value.TargetSize.HasValue) EntraFontSize = value.TargetSize.Value;
                OnPropertyChanged(nameof(IsEntraCustomSelected));
                SetModified();
            }
        }
        public bool IsEntraCustomSelected => SelectedEntraPreset?.IsCustom == true;

        private AppLogLevel _minimumLogLevel;
        public AppLogLevel MinimumLogLevel { get => _minimumLogLevel; set { if (Set(ref _minimumLogLevel, value)) SetModified(); } }

        private int _retentionDays;
        public int RetentionDays { get => _retentionDays; set { if (Set(ref _retentionDays, value)) SetModified(); } }

        private bool _useSavedSearchHistory;
        public bool UseSavedSearchHistory { get => _useSavedSearchHistory; set { if (Set(ref _useSavedSearchHistory, value)) SetModified(); } }

        private int _maxSearchHistory;
        public int MaxSearchHistory { get => _maxSearchHistory; set { if (Set(ref _maxSearchHistory, Math.Max(0, value))) SetModified(); } }

        private bool _useCustomDept;
        public bool UseCustomDept { get => _useCustomDept; set { if (Set(ref _useCustomDept, value)) SetModified(); } }

        private string _deptSource = "Web";
        public string DeptSource
        {
            get => _deptSource;
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (Set(ref _deptSource, value)) SetModified();
            }
        }

        private string _deptUri = string.Empty;
        public string DeptUri { get => _deptUri; set { if (Set(ref _deptUri, value)) SetModified(); } }

        private bool _useCustomLinks;
        public bool UseCustomLinks { get => _useCustomLinks; set { if (Set(ref _useCustomLinks, value)) SetModified(); } }

        private string _linksSource = "Web";
        public string LinksSource
        {
            get => _linksSource;
            set
            {
                if (string.IsNullOrWhiteSpace(value)) return;
                if (Set(ref _linksSource, value)) SetModified();
            }
        }

        private string _linksUri = string.Empty;
        public string LinksUri { get => _linksUri; set { if (Set(ref _linksUri, value)) SetModified(); } }

        private bool _collapseSidebarByDefault;
        public bool CollapseSidebarByDefault
        {
            get => _collapseSidebarByDefault;
            set
            {
                if (Set(ref _collapseSidebarByDefault, value))
                {
                    var settings = App.Settings;
                    settings.Ui.CollapseSidebarByDefault = value;
                    _settings.Ui.CollapseSidebarByDefault = value;
                    _settingsSvc.RequestSave(settings, Globals.g_SettingsPath);
                }
            }
        }

        // --- Window size & position (saved immediately, like the sidebar default) ---
        private bool _rememberWindowPlacement = true;
        public bool RememberWindowPlacement
        {
            get => _rememberWindowPlacement;
            set
            {
                if (!Set(ref _rememberWindowPlacement, value)) return;

                var settings = App.Settings;
                settings.Ui.Window ??= new WindowPlacementSettings();
                settings.Ui.Window.RememberPlacement = value;
                _settings.Ui.Window ??= new WindowPlacementSettings();
                _settings.Ui.Window.RememberPlacement = value;
                _settingsSvc.RequestSave(settings, Globals.g_SettingsPath);
            }
        }

        private static void ResetWindowSize()
        {
            var mainWindow = System.Windows.Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault();
            if (mainWindow is null) return;

            mainWindow.ResetToDefaultSize();
            UiNotify.Info("Window restored to the default size.", showStatusBar: true);
        }

        private bool _enableTrayIcon;
        public bool EnableTrayIcon
        {
            get => _enableTrayIcon;
            set
            {
                if (Set(ref _enableTrayIcon, value))
                {
                    if (!value) { MinimizeToTray = false; CloseToTray = false; }
                    SetModified();
                }
            }
        }

        private bool _minimizeToTray;
        public bool MinimizeToTray { get => _minimizeToTray; set { if (Set(ref _minimizeToTray, value)) SetModified(); } }

        private bool _closeToTray;
        public bool CloseToTray { get => _closeToTray; set { if (Set(ref _closeToTray, value)) SetModified(); } }

        private bool _enableServiceMeow;
        public bool EnableServiceMeow
        {
            get => _enableServiceMeow;
            set { if (Set(ref _enableServiceMeow, value)) SetModified(); }
        }

        private bool _showHomeTips = true;
        public bool ShowHomeTips
        {
            get => _showHomeTips;
            set { if (Set(ref _showHomeTips, value)) SetModified(); }
        }

        private bool _enablePreReleaseChannel;
        public bool EnablePreReleaseChannel { get => _enablePreReleaseChannel; set { if (Set(ref _enablePreReleaseChannel, value)) SetModified(); } }

        private bool _enableQuickSearch;
        public bool EnableQuickSearch { get => _enableQuickSearch; set { if (Set(ref _enableQuickSearch, value)) SetModified(); } }

        private KeyCode _quickSearchModifierKey;
        public KeyCode QuickSearchModifierKey
        {
            get => _quickSearchModifierKey;
            set
            {
                if (!Set(ref _quickSearchModifierKey, value)) return;
                if (_selectedModifierKeyOption?.Key != value)
                {
                    _selectedModifierKeyOption = ModifierKeyOptions.FirstOrDefault(x => x.Key == value);
                    OnPropertyChanged(nameof(SelectedModifierKeyOption));
                }
                SetModified();
            }
        }

        private ModifierKeyOption? _selectedModifierKeyOption;
        public ModifierKeyOption? SelectedModifierKeyOption
        {
            get => _selectedModifierKeyOption;
            set
            {
                if (Set(ref _selectedModifierKeyOption, value) && value != null)
                {
                    QuickSearchModifierKey = value.Key;
                }
            }
        }

        private int _quickSearchDoubleTapMs;
        public int QuickSearchDoubleTapMs { get => _quickSearchDoubleTapMs; set { if (Set(ref _quickSearchDoubleTapMs, value)) SetModified(); } }

        //ADMIN UI PROPERTIES
        private bool _hasUnlockedAdmin;
        public bool HasUnlockedAdmin
        {
            get => _hasUnlockedAdmin;
            set
            {
                if (Set(ref _hasUnlockedAdmin, value))
                {
                    SetModified();
                }
            }
        }

        private bool _showAdminView;
        public bool ShowAdminView
        {
            get => _showAdminView;
            set
            {
                if (Set(ref _showAdminView, value))
                {
                    SetModified();
                }
            }
        }

        private bool _useInternalTestingSources;
        public bool UseInternalTestingSources
        {
            get => _useInternalTestingSources;
            set
            {
                if (Set(ref _useInternalTestingSources, value))
                {
                    SetModified();
                }
            }
        }

        // --- Constructors ---
        public SettingsViewModel()
            : this(App.Services.GetRequiredService<ISettingsService>(),
                   App.Services.GetService<IOutputTextSettingsProvider>(),
                   App.Services.GetService<ISearchService>(),
                   App.Services.GetService<IDepartmentService>(),
                   App.Services.GetService<ILinksService>(),
                   App.Services.GetService<IFileDialogService>())
        { }

        public SettingsViewModel(
            ISettingsService settingsSvc,
            IOutputTextSettingsProvider? notifier,
            ISearchService? searchSvc,
            IDepartmentService? deptService = null,
            ILinksService? linksService = null,
            IFileDialogService? fileDialogs = null)
        {
            _settingsSvc = settingsSvc ?? throw new ArgumentNullException(nameof(settingsSvc));
            _notifier = notifier;
            _searchSvc = searchSvc;
            _fileDialogs = fileDialogs;

            _settings = App.Settings;
            _isDevModeEnabled = _settings.Ui.EnableDevSettings;
            SyncCategories();
            _selectedCategory = Categories.First();

            _settingsSvc.SettingsChanged += (_, newSettings) =>
            {
                if (_suppressSelfReload)
                {
                    _suppressSelfReload = false;
                    return;
                }

                if (!HasUnsavedChanges)
                {
                    UiNotify.RunOnUiAsync(() =>
                    {
                        _settings = newSettings;
                        LoadValuesFromSettings();
                    });
                }
            };

            LoadValuesFromSettings();

            ApplyCommand = new RelayCommand(_ => Apply(deptService, linksService));
            DiscardCommand = new RelayCommand(_ => DiscardChanges(), _ => HasUnsavedChanges);
            ResetDefaultsCommand = new RelayCommand(_ => ResetToFactoryDefaults());
            ExportSettingsCommand = new RelayCommand(_ => ExportSettings());
            ImportSettingsCommand = new RelayCommand(_ => ImportSettings());

            OpenLogsCommand = new RelayCommand(_ => OpenLogsFolder());
            BrowseDeptCommand = new RelayCommand(_ => BrowseForFile(path => DeptUri = path));
            BrowseLinksCommand = new RelayCommand(_ => BrowseForFile(path => LinksUri = path));

            // Developer Diagnostic Commands
            TriggerTestInfoCommand = new RelayCommand(_ => UiNotify.Info("DEBUG: Test info notification triggered.", showStatusBar: true));
            TriggerTestWarningCommand = new RelayCommand(_ => UiNotify.Warn("DEBUG: Test non-sticky warning notification triggered.", sticky: false));
            TriggerTestStickyWarningCommand = new RelayCommand(_ => UiNotify.Warn("DEBUG: Persistent sticky warning. Click the dismiss button to clear.", sticky: true, key: "DEBUG_STICKY_WARN"));
            TriggerTestStickyErrorCommand = new RelayCommand(_ =>
            {
                var testError = new StatusItemBuilder()
                    .Key("DEBUG_STICKY_ERROR")
                    .Level(StatusLevel.Error)
                    .Sticky()
                    .Priority(1)
                    .Text("DEBUG: This is a persistent high-priority error. Test the ")
                    .Bold("✕")
                    .Text(" button!")
                    .Build();

                UiNotify.Push(testError);
            });
            ClearStatusBarCommand = new RelayCommand(_ => UiNotify.ClearStatus());

            // Shortcuts Commands
            AddCustomShortcutCommand = new RelayCommand(_ => AddCustomShortcut());
            RemoveShortcutCommand = new RelayCommand(p => RemoveShortcut(p as HomeShortcutItem));
            MoveShortcutUpCommand = new RelayCommand(p => MoveShortcutUp(p as HomeShortcutItem));
            MoveShortcutDownCommand = new RelayCommand(p => MoveShortcutDown(p as HomeShortcutItem));
            ResetShortcutsCommand = new RelayCommand(_ => ResetShortcutsToDefaults());
            ResetWindowSizeCommand = new RelayCommand(_ => ResetWindowSize());
            SetPresetSizeCommand = new RelayCommand(param =>
            {
                if (param is string s && double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sz))
                {
                    DefaultFontSize = sz;
                }
                else if (param is double d)
                {
                    DefaultFontSize = d;
                }
            });
        }

        public void SyncExternalAdminAndDevState(bool hasUnlockedAdmin, bool showAdminView, bool isDevModeEnabled)
        {
            if (Set(ref _hasUnlockedAdmin, hasUnlockedAdmin, nameof(HasUnlockedAdmin)))
            {
                _settings.Ui.HasUnlockedAdmin = hasUnlockedAdmin;
            }
            if (Set(ref _showAdminView, showAdminView, nameof(ShowAdminView)))
            {
                _settings.Ui.ShowAdminView = showAdminView;
            }
            if (Set(ref _isDevModeEnabled, isDevModeEnabled, nameof(IsDevModeEnabled)))
            {
                _settings.Ui.EnableDevSettings = isDevModeEnabled;
                SyncCategories();
            }
        }

        private void SyncCategories()
        {
            if (Categories.Count == 0)
            {
                foreach (var cat in _baseCategories)
                {
                    Categories.Add(cat);
                }
            }

            if (_isDevModeEnabled)
            {
                if (!Categories.Contains(_devCategory))
                {
                    Categories.Add(_devCategory);
                }
            }
            else
            {
                if (SelectedCategory == _devCategory)
                {
                    SelectedCategory = Categories.FirstOrDefault() ?? _baseCategories[0];
                }
                Categories.Remove(_devCategory);
            }

            if (!Categories.Contains(SelectedCategory))
            {
                SelectedCategory = Categories.FirstOrDefault() ?? _baseCategories[0];
            }
        }

        // --- Logic ---

        private void LoadValuesFromSettings()
        {
            _settings.ApplyDefaultsAndClamp();

            DefaultFontSize = _settings.Ui.Font.DefaultSize;
            SyncPresetToSize(DefaultFontSize, p => _selectedUnifiedPreset = p, nameof(SelectedUnifiedPreset), nameof(IsUnifiedCustomSelected));

            UsePerViewOverride = _settings.Ui.Font.ViewFontSizeOverride;
            UserFontSize = GetViewSize("UserView", DefaultFontSize);
            SyncPresetToSize(UserFontSize, p => _selectedUserPreset = p, nameof(SelectedUserPreset), nameof(IsUserCustomSelected));

            ComputerFontSize = GetViewSize("ComputerView", DefaultFontSize);
            SyncPresetToSize(ComputerFontSize, p => _selectedComputerPreset = p, nameof(SelectedComputerPreset), nameof(IsComputerCustomSelected));

            GroupFontSize = GetViewSize("GroupView", DefaultFontSize);
            SyncPresetToSize(GroupFontSize, p => _selectedGroupPreset = p, nameof(SelectedGroupPreset), nameof(IsGroupCustomSelected));

            EntraFontSize = GetViewSize("EntraView", DefaultFontSize);
            SyncPresetToSize(EntraFontSize, p => _selectedEntraPreset = p, nameof(SelectedEntraPreset), nameof(IsEntraCustomSelected));

            MinimumLogLevel = _settings.Logging.MinimumLevel;
            RetentionDays = _settings.Logging.RetentionDays;

            UseSavedSearchHistory = _settings.Ui.Search.UseSavedSearchHistory;
            EnsureHistoryOption(_settings.Ui.Search.MaxSearchHistory);
            MaxSearchHistory = _settings.Ui.Search.MaxSearchHistory;

            UseCustomDept = _settings.Paths.DepartmentData.UseCustomSource;
            DeptSource = MatchSourceOption(_settings.Paths.DepartmentData.Source);
            DeptUri = _settings.Paths.DepartmentData.Uri;

            UseCustomLinks = _settings.Paths.LinksData.UseCustomSource;
            LinksSource = MatchSourceOption(_settings.Paths.LinksData.Source);
            LinksUri = _settings.Paths.LinksData.Uri;

            EnableTrayIcon = _settings.Ui.Tray.EnableTrayIcon;
            MinimizeToTray = _settings.Ui.Tray.MinimizeToTray;
            CloseToTray = _settings.Ui.Tray.CloseToTray;
            _collapseSidebarByDefault = _settings.Ui.CollapseSidebarByDefault;
            OnPropertyChanged(nameof(CollapseSidebarByDefault));
            _rememberWindowPlacement = _settings.Ui.Window?.RememberPlacement ?? true;
            OnPropertyChanged(nameof(RememberWindowPlacement));

            EnableServiceMeow = _settings.Ui.ServiceMeow.Enabled;
            ShowHomeTips = _settings.Ui.Tips?.Enabled ?? true;
            EnablePreReleaseChannel = _settings.Updates.EnablePreReleaseChannel;

            EnableQuickSearch = _settings.QuickSearch.Enabled;
            QuickSearchModifierKey = _settings.QuickSearch.ModifierKeyCode;
            SelectedModifierKeyOption = ModifierKeyOptions.FirstOrDefault(x => x.Key == _settings.QuickSearch.ModifierKeyCode) ?? ModifierKeyOptions[0];
            QuickSearchDoubleTapMs = _settings.QuickSearch.DoubleTapThresholdMs;

            // Load Shortcuts
            Shortcuts.Clear();
            _settings.Ui.Shortcuts.Normalize();
            foreach (var s in _settings.Ui.Shortcuts.Items.OrderBy(x => x.Order))
            {
                var clone = s.Clone();
                clone.PropertyChanged += (_, _) => SetModified();
                Shortcuts.Add(clone);
            }
            OnPropertyChanged(nameof(CanAddShortcut));

            // Load Admin & Dev State
            HasUnlockedAdmin = _settings.Ui.HasUnlockedAdmin;
            ShowAdminView = _settings.Ui.ShowAdminView;
            IsDevModeEnabled = _settings.Ui.EnableDevSettings;
            UseInternalTestingSources = _settings.Updates.UseInternalTestingSources;

            HasUnsavedChanges = false;
            StatusMessage = "Settings are up to date.";
        }

        private void ResetToFactoryDefaults()
        {
            var res = System.Windows.MessageBox.Show(
                "This will reset all preferences and data paths to factory defaults. Proceed?",
                "Reset to Defaults", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning);

            if (res != System.Windows.MessageBoxResult.Yes) return;

            // Stage fresh defaults; Apply persists them.
            StageSettings(new AppSettings(), "Factory defaults loaded. Click Apply to save.");
            UiNotify.Info("Defaults loaded. Apply to confirm.", showStatusBar: true);
        }

        /// <summary>
        /// Swaps the working settings object and refreshes bindings to its sub-objects.
        /// </summary>
        private void ReplaceWorkingSettings(AppSettings s)
        {
            _settings = s;
            OnPropertyChanged(nameof(LinksSettings));
            OnPropertyChanged(nameof(SearchSettings));
            OnPropertyChanged(nameof(TraySettings));
            OnPropertyChanged(nameof(ServiceMeowSettings));
        }

        /// <summary>
        /// Loads a candidate settings object into the form without saving; Apply persists, Discard reverts.
        /// </summary>
        private void StageSettings(AppSettings s, string statusMessage)
        {
            ReplaceWorkingSettings(s);
            LoadValuesFromSettings();
            HasUnsavedChanges = true;
            StatusMessage = statusMessage;
        }

        private void DiscardChanges()
        {
            // Revert to the persisted settings, not the working copy (which may hold a staged import/reset).
            ReplaceWorkingSettings(App.Settings);
            LoadValuesFromSettings();
        }

        private async void ExportSettings()
        {
            if (_fileDialogs == null)
            {
                UiNotify.Warn("File dialogs are unavailable; cannot export settings.");
                return;
            }

            if (HasUnsavedChanges)
            {
                var proceed = System.Windows.MessageBox.Show(
                    "You have unsaved changes. The export will contain your last applied settings, not the unsaved changes.\n\nContinue?",
                    "Export Settings", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
                if (proceed != System.Windows.MessageBoxResult.Yes) return;
            }

            var path = _fileDialogs.SaveFile(
                $"DSA-settings-{DateTime.Now:yyyyMMdd}.json",
                "JSON Settings (*.json)|*.json",
                "Export Settings");
            if (string.IsNullOrWhiteSpace(path)) return;

            try
            {
                await _settingsSvc.ExportAsync(App.Settings, path);
                UiNotify.Info($"Settings exported to {Path.GetFileName(path)}.", showStatusBar: true);
            }
            catch (Exception ex)
            {
                Log.Error("Settings", $"Failed to export settings to \"{path}\"", ex);
                UiNotify.Error("Export Failed", ex.Message, alsoStatusBar: true);
            }
        }

        private async void ImportSettings()
        {
            if (_fileDialogs == null)
            {
                UiNotify.Warn("File dialogs are unavailable; cannot import settings.");
                return;
            }

            var path = _fileDialogs.OpenFile(
                "JSON Settings (*.json)|*.json|All Files (*.*)|*.*",
                "Import Settings");
            if (string.IsNullOrWhiteSpace(path)) return;

            SettingsImportResult result;
            try
            {
                result = await _settingsSvc.ImportAsync(path, App.Settings);
            }
            catch (InvalidDataException ex)
            {
                UiNotify.Warn(ex.Message);
                return;
            }
            catch (Exception ex)
            {
                Log.Error("Settings", $"Failed to import settings from \"{path}\"", ex);
                UiNotify.Error("Import Failed", ex.Message, alsoStatusBar: true);
                return;
            }

            var message = $"Replace all settings (except window position) with the contents of \"{Path.GetFileName(path)}\"?\n\n" +
                          "Values will be loaded into this page. Nothing is saved until you click Apply.";
            if (result.IsNewerSchema)
            {
                message += "\n\nNote: this file was created by a newer version of the app. Settings this version doesn't recognize will be ignored.";
            }

            var confirm = System.Windows.MessageBox.Show(
                message, "Import Settings", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
            if (confirm != System.Windows.MessageBoxResult.Yes) return;

            StageSettings(result.Settings, "Imported settings loaded. Click Apply to save.");
            UiNotify.Info("Settings imported. Apply to confirm.", showStatusBar: true);
        }

        private void AddCustomShortcut()
        {
            if (Shortcuts.Count >= HomeShortcutsSettings.MaxShortcuts)
            {
                UiNotify.Warn($"Maximum of {HomeShortcutsSettings.MaxShortcuts} shortcuts reached.");
                return;
            }

            if (string.IsNullOrWhiteSpace(NewShortcutTitle) || string.IsNullOrWhiteSpace(NewShortcutTarget))
            {
                UiNotify.Warn("Please provide both a Title and Target URL/route for the shortcut.");
                return;
            }

            var item = new HomeShortcutItem
            {
                Id = Guid.NewGuid().ToString("N")[..8],
                Title = NewShortcutTitle.Trim(),
                Description = NewShortcutDescription.Trim(),
                Target = NewShortcutTarget.Trim(),
                Icon = string.IsNullOrWhiteSpace(NewShortcutGlyph) ? Glyphs.Links : NewShortcutGlyph,
                ColorPreset = ShortcutColorPresets.Normalize(NewShortcutColor),
                IsCustom = true,
                Order = Shortcuts.Count
            };

            item.PropertyChanged += (_, _) => SetModified();
            Shortcuts.Add(item);
            OnPropertyChanged(nameof(CanAddShortcut));

            NewShortcutTitle = string.Empty;
            NewShortcutDescription = string.Empty;
            NewShortcutTarget = string.Empty;
            NewShortcutGlyph = Glyphs.Links;
            NewShortcutColor = ShortcutColorPresets.Presets[Shortcuts.Count % ShortcutColorPresets.Presets.Count];

            SetModified();
            UiNotify.Info($"Added shortcut '{item.Title}'. Click Apply to save.", showStatusBar: true);
        }

        private void RemoveShortcut(HomeShortcutItem? item)
        {
            if (item == null) return;
            if (!Shortcuts.Remove(item)) return;
            for (int i = 0; i < Shortcuts.Count; i++) Shortcuts[i].Order = i;
            OnPropertyChanged(nameof(CanAddShortcut));
            SetModified();
        }

        private void MoveShortcutUp(HomeShortcutItem? item)
        {
            if (item == null) return;
            int idx = Shortcuts.IndexOf(item);
            if (idx > 0)
            {
                Shortcuts.Move(idx, idx - 1);
                for (int i = 0; i < Shortcuts.Count; i++) Shortcuts[i].Order = i;
                SetModified();
            }
        }

        private void MoveShortcutDown(HomeShortcutItem? item)
        {
            if (item == null) return;
            int idx = Shortcuts.IndexOf(item);
            if (idx < 0 || idx >= Shortcuts.Count - 1) return;
            Shortcuts.Move(idx, idx + 1);
            for (int i = 0; i < Shortcuts.Count; i++) Shortcuts[i].Order = i;
            SetModified();
        }

        private void ResetShortcutsToDefaults()
        {
            var res = System.Windows.MessageBox.Show(
                "Reset Quick Shortcuts to factory defaults?",
                "Reset Shortcuts", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);

            if (res != System.Windows.MessageBoxResult.Yes) return;

            Shortcuts.Clear();
            var defaults = new HomeShortcutsSettings();
            defaults.Normalize();
            foreach (var s in defaults.Items)
            {
                s.PropertyChanged += (_, _) => SetModified();
                Shortcuts.Add(s);
            }
            OnPropertyChanged(nameof(CanAddShortcut));
            SetModified();
            UiNotify.Info("Shortcuts reset to defaults. Click Apply to save.", showStatusBar: true);
        }

        private void SetModified()
        {
            if (!HasUnsavedChanges) HasUnsavedChanges = true;
        }

        private async void Apply(IDepartmentService? deptService, ILinksService? linksService)
        {
            try
            {
                // 1. Detect changes by comparing UI properties against the current active settings.
                var active = App.Settings;

                bool deptChanged = active.Paths.DepartmentData.UseCustomSource != UseCustomDept ||
                                   !string.Equals(active.Paths.DepartmentData.Source, DeptSource, StringComparison.OrdinalIgnoreCase) ||
                                   !string.Equals(active.Paths.DepartmentData.Uri, DeptUri);

                bool linksChanged = active.Paths.LinksData.UseCustomSource != UseCustomLinks ||
                                    !string.Equals(active.Paths.LinksData.Source, LinksSource, StringComparison.OrdinalIgnoreCase) ||
                                    !string.Equals(active.Paths.LinksData.Uri, LinksUri);

                bool trayChanged = active.Ui.Tray.EnableTrayIcon != EnableTrayIcon;

                // 2. Sync UI Properties -> Local _settings object
                _settings.Ui.Font.DefaultSize = DefaultFontSize;
                _settings.Ui.Font.ViewFontSizeOverride = UsePerViewOverride;
                UpsertViewSize("UserView", UserFontSize);
                UpsertViewSize("ComputerView", ComputerFontSize);
                UpsertViewSize("GroupView", GroupFontSize);
                UpsertViewSize("EntraView", EntraFontSize);

                _settings.Logging.MinimumLevel = MinimumLogLevel;
                _settings.Logging.RetentionDays = RetentionDays == -1 ? 36500 : Math.Max(1, RetentionDays);

                _settings.Ui.Search.UseSavedSearchHistory = UseSavedSearchHistory;
                _settings.Ui.Search.MaxSearchHistory = MaxSearchHistory;

                _settings.Paths.DepartmentData.UseCustomSource = UseCustomDept;
                _settings.Paths.DepartmentData.Source = DeptSource;
                _settings.Paths.DepartmentData.Uri = DeptUri;

                _settings.Paths.LinksData.UseCustomSource = UseCustomLinks;
                _settings.Paths.LinksData.Source = LinksSource;
                _settings.Paths.LinksData.Uri = LinksUri;

                _settings.Ui.Tray.EnableTrayIcon = EnableTrayIcon;
                _settings.Ui.Tray.MinimizeToTray = MinimizeToTray;
                _settings.Ui.Tray.CloseToTray = CloseToTray;
                _settings.Ui.ServiceMeow.Enabled = EnableServiceMeow;
                _settings.Ui.Tips ??= new HomeTipsSettings();
                _settings.Ui.Tips.Enabled = ShowHomeTips;
                _settings.Updates.EnablePreReleaseChannel = EnablePreReleaseChannel;

                _settings.QuickSearch.Enabled = EnableQuickSearch;
                _settings.QuickSearch.ModifierKeyCode = SelectedModifierKeyOption?.Key ?? QuickSearchModifierKey;
                _settings.QuickSearch.DoubleTapThresholdMs = QuickSearchDoubleTapMs;

                // Sync Shortcuts
                _settings.Ui.Shortcuts.Items = Shortcuts.Select((s, idx) =>
                {
                    var clone = s.Clone();
                    clone.Order = idx;
                    return clone;
                }).ToList();
                _settings.Ui.Shortcuts.Normalize();

                // Sync Admin & Dev State
                _settings.Ui.HasUnlockedAdmin = HasUnlockedAdmin;
                _settings.Ui.ShowAdminView = ShowAdminView;
                _settings.Ui.EnableDevSettings = IsDevModeEnabled;
                _settings.Ui.CollapseSidebarByDefault = CollapseSidebarByDefault;
                _settings.Updates.UseInternalTestingSources = UseInternalTestingSources;

                _settings.ApplyDefaultsAndClamp();

                // 3. Transfer the data to the global reference.
                active.Ui = _settings.Ui;
                active.Paths = _settings.Paths;
                active.Logging = _settings.Logging;
                active.Updates = _settings.Updates;
                active.Meta = _settings.Meta;
                active.QuickSearch = _settings.QuickSearch;

                // 4. Save the global object to disk (FIXED PATH)
                await _settingsSvc.SaveAsync(active, Globals.g_SettingsPath);

                // 5. Update UI state
                HasUnsavedChanges = false;
                StatusMessage = "Settings successfully applied!";
                UiNotify.Info("Settings applied.", showStatusBar: true);

                // 6. Trigger Side Effects
                Log.ApplySettings(active);
                _searchSvc?.ConfigureHistory(active.Ui.Search.UseSavedSearchHistory, active.Ui.Search.MaxSearchHistory);
                if (!active.Ui.Search.UseSavedSearchHistory) _searchSvc?.ClearHistory();

                var quickSearchSvc = App.Services.GetService<IQuickSearchService>();
                quickSearchSvc?.Configure(active.QuickSearch);

                if (deptChanged) _ = deptService?.ReloadDataAsync();
                if (linksChanged) _ = linksService?.ReloadLinksDataAsync();

                if (trayChanged)
                {
                    UiNotify.RunOnUi(() =>
                    {
                        if (System.Windows.Application.Current is App myApp) myApp.ToggleTrayIcon(EnableTrayIcon);
                    });
                }

                _notifier?.NotifyChanged();

                // Broadcast so other views (Home shortcuts/tips, admin nav) pick up the applied settings.
                _suppressSelfReload = true;
                _settingsSvc.NotifyChanged(active);

                // 7. Success Message Timer
                await Task.Delay(3000);
                if (!HasUnsavedChanges)
                {
                    StatusMessage = "Settings are up to date.";
                }
            }
            catch (Exception ex)
            {
                StatusMessage = "Error saving settings.";
                UiNotify.Error("Settings Error", ex.Message, alsoStatusBar: true);
                Log.Error("Settings", "Failed to apply settings", ex);
            }
        }

        private void OpenLogsFolder()
        {
            var dir = ResolveLogDirCompat(_settingsSvc, _settings);
            try { Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true }); }
            catch
            {
                // ignored
            }
        }

        private static void BrowseForFile(Action<string> onPathSelected)
        {
            var dlg = new OpenFileDialog
            {
                Filter = "JSON Data (*.json)|*.json|All Files (*.*)|*.*",
                Title = "Select Data File",
                CheckFileExists = true
            };

            if (dlg.ShowDialog() == true) onPathSelected(dlg.FileName);
        }

        // --- Helpers ---
        private string MatchSourceOption(string input) =>
            DataSourceOptions.FirstOrDefault(x => x.Equals(input, StringComparison.OrdinalIgnoreCase)) ?? "Web";

        private void SyncPerViewToDefault()
        {
            UserFontSize = DefaultFontSize;
            ComputerFontSize = DefaultFontSize;
            GroupFontSize = DefaultFontSize;
            EntraFontSize = DefaultFontSize;
            SyncPresetToSize(UserFontSize, p => _selectedUserPreset = p, nameof(SelectedUserPreset), nameof(IsUserCustomSelected));
            SyncPresetToSize(ComputerFontSize, p => _selectedComputerPreset = p, nameof(SelectedComputerPreset), nameof(IsComputerCustomSelected));
            SyncPresetToSize(GroupFontSize, p => _selectedGroupPreset = p, nameof(SelectedGroupPreset), nameof(IsGroupCustomSelected));
            SyncPresetToSize(EntraFontSize, p => _selectedEntraPreset = p, nameof(SelectedEntraPreset), nameof(IsEntraCustomSelected));
        }

        private void SyncPresetToSize(double size, Action<TypographyPresetOption> assign, string propName, string customPropName)
        {
            var match = TypographyPresets.FirstOrDefault(p => p.TargetSize.HasValue && Math.Abs(p.TargetSize.Value - size) < 0.05);
            var target = match ?? TypographyPresets.First(p => p.IsCustom);
            assign(target);
            OnPropertyChanged(propName);
            OnPropertyChanged(customPropName);
        }

        private double GetViewSize(string key, double fallback)
        {
            if (_settings.Ui.ViewFontSizes.TryGetValue(key, out var entry) && entry is { FontSize: > 0 })
                return UiLimits.ClampFontSize(entry.FontSize);
            return UiLimits.ClampFontSize(fallback);
        }

        private void UpsertViewSize(string key, double size)
        {
            if (!_settings.Ui.ViewFontSizes.TryGetValue(key, out var entry))
                _settings.Ui.ViewFontSizes[key] = entry = new ViewFontSetting();

            if (entry.FontSize == size) return;
            entry.FontSize = UiLimits.ClampFontSize(size);
            SetModified();
        }

        private void EnsureHistoryOption(int value)
        {
            if (HistorySizeOptions.Contains(value)) return;
            HistorySizeOptions.Add(value);
            HistorySizeOptions.Sort();
            OnPropertyChanged(nameof(HistorySizeOptions));
        }

        private static void TryFlushPendingSaves(ISettingsService svc)
        {
            try
            {
                var methodInfo = svc.GetType().GetMethod("FlushPendingSaves", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                methodInfo?.Invoke(svc, null);
            }
            catch
            {
                // ignored
            }
        }

        private static string ResolveLogDirCompat(ISettingsService svc, AppSettings s)
        {
            try
            {
                var methodInfo = svc.GetType().GetMethod("ResolveLogDir", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                if (methodInfo != null)
                {
                    var val = methodInfo.Invoke(svc, [s]) as string;
                    if (!string.IsNullOrWhiteSpace(val)) return val;
                }
            }
            catch
            {
                // ignored
            }

            Directory.CreateDirectory(Globals.g_LogsDir);
            return Globals.g_LogsDir;
        }
    }
}
