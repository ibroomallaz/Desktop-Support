using DSAMVVM.Core.Utilities;
using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.Model;
using DSAMVVM.MVVM.Model.Config;
using DSAMVVM.MVVM.Model.Config.UI;
using DSAMVVM.MVVM.Model.Schemas;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.IO;
using System.Text;

namespace DSAMVVM.Core.Services.Infrastructure
{
    /// <summary>
    /// Manages loading, validating, sanitizing, and persisting <see cref="AppSettings"/> JSON files.
    /// </summary>
    public class SettingsService : ISettingsService
    {
        private const string Tag = "SettingsService";
        private const int MinFont = (int)UiLimits.MinFontSize;
        private const int MaxFont = (int)UiLimits.MaxFontSize;

        /// <summary>
        /// Occurs when application settings are updated or reloaded.
        /// </summary>
        public event EventHandler<AppSettings>? SettingsChanged;

        // Load / Save (core)

        /// <summary>
        /// Loads settings from the specified file path, falling back to defaults if missing or corrupted.
        /// </summary>
        public async Task<AppSettings> LoadAsync(string settingsPath, CancellationToken ct = default)
        {
            var path = Expand(settingsPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            Log.Debug(Tag, $"LoadAsync: attempting to load settings from \"{path}\".");

            AppSettings settings;

            if (File.Exists(path))
            {
                try
                {
                    var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);
                    settings = JsonConvert.DeserializeObject<AppSettings>(json) ?? new AppSettings();
                    Log.Info(Tag, $"LoadAsync: loaded settings ({json?.Length ?? 0} bytes).");
                }
                catch (Exception ex)
                {
                    Log.Warn(Tag, $"LoadAsync: failed to read settings, using defaults. Reason: {ex.Message}");
                    settings = new AppSettings();
                }
            }
            else
            {
                Log.Info(Tag, "LoadAsync: settings file not found. Creating with defaults.");
                settings = new AppSettings();
                try
                {
                    await SaveAsync(settings, path, ct).ConfigureAwait(false);
                    Log.Info(Tag, "LoadAsync: created default settings file successfully.");
                }
                catch (Exception ex)
                {
                    Log.Warn(Tag, $"LoadAsync: failed to write default settings file. Reason: {ex.Message}");
                }
            }

            settings.ApplyDefaultsAndClamp();
            return settings;
        }

        /// <summary>
        /// Persists settings to disk, validating and sanitizing options before writing.
        /// </summary>
        public async Task SaveAsync(AppSettings settings, string settingsPath, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(settings);

            var path = Expand(settingsPath);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);

            settings.ApplyDefaultsAndClamp();
            TryTouchMeta(settings);

            Log.Debug(Tag, $"SaveAsync: persisting settings to \"{path}\".");

            var json = JsonConvert.SerializeObject(settings, Formatting.Indented);
            await WriteAtomicAsync(path, json, ct).ConfigureAwait(false);

            Log.Info(Tag, "SaveAsync: settings successfully written to disk.");
        }

        // Export / Import

        /// <summary>
        /// Writes a portable copy of <paramref name="settings"/> to <paramref name="destinationPath"/>.
        /// Machine-specific window placement is stripped; the live settings object is not modified.
        /// </summary>
        public async Task ExportAsync(AppSettings settings, string destinationPath, CancellationToken ct = default)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

            var path = Expand(destinationPath);
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            var root = JObject.FromObject(settings, JsonSerializer.CreateDefault());
            (root[nameof(AppSettings.Ui)] as JObject)?.Remove(nameof(Ui.Window));
            if (root[nameof(AppSettings.Meta)] is JObject meta)
            {
                meta[nameof(SettingsMeta.LastUpdatedUtc)] = DateTime.UtcNow;
            }

            await WriteAtomicAsync(path, root.ToString(Formatting.Indented), ct).ConfigureAwait(false);
            Log.Info(Tag, $"ExportAsync: settings exported to \"{path}\".");
        }

        /// <summary>
        /// Reads and validates an exported settings file. The local window placement from
        /// <paramref name="current"/> is kept. Nothing is persisted.
        /// </summary>
        /// <exception cref="InvalidDataException">The file is not valid JSON or is not a settings file.</exception>
        public async Task<SettingsImportResult> ImportAsync(string sourcePath, AppSettings current, CancellationToken ct = default)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
            ArgumentNullException.ThrowIfNull(current);

            var path = Expand(sourcePath);
            var json = await File.ReadAllTextAsync(path, ct).ConfigureAwait(false);

            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                Log.Warn(Tag, $"ImportAsync: \"{path}\" is not valid JSON. Reason: {ex.Message}");
                throw new InvalidDataException("The selected file is not a valid settings file (it could not be read as JSON).", ex);
            }

            // Guard against importing an unrelated JSON file (e.g. departments.json), which would
            // otherwise silently deserialize to all defaults.
            bool looksLikeSettings = root.Property(nameof(AppSettings.Ui), StringComparison.OrdinalIgnoreCase) != null
                                     || root.Property(nameof(AppSettings.Paths), StringComparison.OrdinalIgnoreCase) != null;
            if (!looksLikeSettings)
            {
                Log.Warn(Tag, $"ImportAsync: \"{path}\" does not contain settings sections.");
                throw new InvalidDataException("The selected file does not look like a Desktop Support App settings file.");
            }

            // Check the schema before deserializing; SettingsMeta.OnDeserialized only upgrades older versions.
            var schema = root.SelectToken($"{nameof(AppSettings.Meta)}.{nameof(SettingsMeta.SchemaVersion)}")?.Value<int?>() ?? 0;
            bool isNewer = schema > Globals.g_SettingsSchema;

            AppSettings imported;
            try
            {
                imported = root.ToObject<AppSettings>(JsonSerializer.CreateDefault()) ?? new AppSettings();
            }
            catch (JsonException ex)
            {
                Log.Warn(Tag, $"ImportAsync: failed to map \"{path}\" to settings. Reason: {ex.Message}");
                throw new InvalidDataException("The selected settings file contains values that could not be read.", ex);
            }

            // Window placement is machine-specific: always keep the local one.
            imported.Ui.Window = current.Ui.Window;
            imported.ApplyDefaultsAndClamp();

            Log.Info(Tag, $"ImportAsync: loaded settings from \"{path}\" (schema {schema}{(isNewer ? ", newer than app" : "")}).");
            return new SettingsImportResult(imported, isNewer);
        }

        // Paths

        public string ResolveDeptPath(AppSettings s)
        {
            var dept = s.Paths.DepartmentData;
            string dataDir;

            if (dept.UseCustomSource && dept.Source.Equals("File", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(dept.Uri))
                {
                    var expanded = Expand(dept.Uri);
                    Log.Debug(Tag, $"ResolveDeptPath: using custom file path \"{expanded}\".");
                    return expanded;
                }
                Log.Warn(Tag, "ResolveDeptPath: custom file path is empty, falling back to local app data.");
            }

            dataDir = Globals.g_DataDir;

            Directory.CreateDirectory(dataDir);
            Log.Debug(Tag, $"ResolveDeptPath: resolved directory \"{dataDir}\".");
            return dataDir;
        }

        public string ResolveLogDir(AppSettings s)
        {
            Directory.CreateDirectory(Globals.g_LogsDir);
            return Globals.g_LogsDir;
        }

        // Font sizing

        public double GetFontSizeFor(string viewName, AppSettings s, double min = MinFont, double max = MaxFont)
        {
            double result;
            if (s.Ui.Font.ViewFontSizeOverride &&
                s.Ui.ViewFontSizes.TryGetValue(viewName, out var v) &&
                v.FontSize > 0)
            {
                result = Math.Clamp(v.FontSize, min, max);
                Log.Debug(Tag, $"GetFontSizeFor[{viewName}]: using per-view={v.FontSize} -> {result}.");
            }
            else
            {
                var def = s.Ui.Font.DefaultSize > 0 ? s.Ui.Font.DefaultSize : UiLimits.DefaultFontSize;
                result = Math.Clamp(def, min, max);
                Log.Debug(Tag, $"GetFontSizeFor[{viewName}]: using default={def} -> {result}.");
            }

            return result;
        }

        public double AdjustOutputFontSize(AppSettings s, string? viewName, int delta, bool preferPerView)
        {
            ArgumentNullException.ThrowIfNull(s);

            if (preferPerView && !string.IsNullOrWhiteSpace(viewName))
            {
                var current = GetFontSizeFor(viewName, s);
                var next = (int)Math.Clamp(current + delta, MinFont, MaxFont);

                if (!s.Ui.ViewFontSizes.TryGetValue(viewName, out var entry))
                {
                    entry = new ViewFontSetting();
                    s.Ui.ViewFontSizes[viewName] = entry;
                }
                entry.FontSize = next;

                Log.Info(Tag, $"AdjustOutputFontSize: per-view \"{viewName}\" {current} -> {next} (delta {delta}).");
                return next;
            }
            else
            {
                var current = s.Ui.Font.DefaultSize > 0 ? s.Ui.Font.DefaultSize : UiLimits.DefaultFontSize;
                var next = (int)Math.Clamp(current + delta, MinFont, MaxFont);
                s.Ui.Font.DefaultSize = next;

                Log.Info(Tag, $"AdjustOutputFontSize: global default {current} -> {next} (delta {delta}).");
                return next;
            }
        }

        public void ResetOutputFontSize(AppSettings s, string? viewName, bool preferPerView, int defaultSize = 12)
        {
            ArgumentNullException.ThrowIfNull(s);

            if (preferPerView && !string.IsNullOrWhiteSpace(viewName))
            {
                if (s.Ui.ViewFontSizes.Remove(viewName))
                {
                    Log.Info(Tag, $"ResetOutputFontSize: removed per-view override for \"{viewName}\".");
                }
                else
                {
                    Log.Debug(Tag, $"ResetOutputFontSize: no per-view override existed for \"{viewName}\".");
                }
            }
            else
            {
                var clamped = Math.Clamp(defaultSize, MinFont, MaxFont);
                var prev = s.Ui.Font.DefaultSize;
                s.Ui.Font.DefaultSize = clamped;
                Log.Info(Tag, $"ResetOutputFontSize: global default {prev} -> {clamped}.");
            }
        }

        // Debounced save

        private readonly Lock _saveGate = new();
        private Timer? _saveTimer;
        private AppSettings? _pendingSettings;
        private string? _pendingPath;
        private static readonly TimeSpan SaveDebounce = TimeSpan.FromMilliseconds(500);

        public void RequestSave(AppSettings? s, string settingsPath)
        {
            if (s is null || string.IsNullOrWhiteSpace(settingsPath)) return;

            // Broadcast change immediately so UI updates instantly
            UiNotify.RunOnUiAsync(() => SettingsChanged?.Invoke(this, s));

            lock (_saveGate)
            {
                _pendingSettings = s;
                _pendingPath = Expand(settingsPath);

                _saveTimer?.Dispose();
                _saveTimer = new Timer(async _ =>
                {
                    AppSettings? toSave;
                    string? path;

                    lock (_saveGate)
                    {
                        toSave = _pendingSettings;
                        path = _pendingPath;
                        _pendingSettings = null;
                        _pendingPath = null;
                        _saveTimer?.Dispose();
                        _saveTimer = null;
                    }

                    if (toSave == null || string.IsNullOrWhiteSpace(path)) return;
                    Log.Debug(Tag, $"RequestSave[TIMER]: persisting queued settings to \"{path}\".");
                    try
                    {
                        await SaveAsync(toSave, path).ConfigureAwait(false);
                        Log.Info(Tag, "RequestSave[TIMER]: settings persisted.");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn(Tag, $"RequestSave[TIMER]: SaveAsync failed. Will rely on later flush. Reason: {ex.Message}");
                    }
                }, null, SaveDebounce, Timeout.InfiniteTimeSpan);

                Log.Debug(Tag, $"RequestSave: scheduled debounce write for \"{_pendingPath}\" in {SaveDebounce.TotalMilliseconds} ms.");
            }
        }

        public void FlushPendingSaves()
        {
            lock (_saveGate)
            {
                _saveTimer?.Dispose();
                _saveTimer = null;

                if (_pendingSettings != null && !string.IsNullOrWhiteSpace(_pendingPath))
                {
                    try
                    {
                        Log.Debug(Tag, $"FlushPendingSaves: flushing queued save to \"{_pendingPath}\".");
                        SaveAsync(_pendingSettings, _pendingPath).GetAwaiter().GetResult();
                        Log.Info(Tag, "FlushPendingSaves: flushed successfully.");
                    }
                    catch (Exception ex)
                    {
                        Log.Warn(Tag, $"FlushPendingSaves: flush failed. Reason: {ex.Message}");
                    }
                    finally
                    {
                        _pendingSettings = null;
                        _pendingPath = null;
                    }
                }
                else
                {
                    Log.Debug(Tag, "FlushPendingSaves: nothing pending.");
                }
            }
        }

        public void NotifyChanged(AppSettings s)
        {
            ArgumentNullException.ThrowIfNull(s);
            UiNotify.RunOnUiAsync(() => SettingsChanged?.Invoke(this, s));
        }

        // Helpers

        private static async Task WriteAtomicAsync(string path, string json, CancellationToken ct)
        {
            var tmp = path + ".tmp";
            await File.WriteAllTextAsync(tmp, json, Encoding.UTF8, ct).ConfigureAwait(false);
            File.Move(tmp, path, overwrite: true);
        }

        private static string Expand(string? path) =>
            Environment.ExpandEnvironmentVariables(path ?? string.Empty);

        private static void TryTouchMeta(AppSettings s)
        {
            try
            {
                var meta = s.Meta;
                var prop = meta.GetType().GetProperty("LastUpdatedUtc");
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(meta, DateTime.UtcNow);
                }
            }
            catch
            {
                // best effort only
            }
        }
    }
}
