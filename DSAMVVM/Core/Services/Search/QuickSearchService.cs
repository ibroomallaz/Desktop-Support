using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.Model.Config;
using SharpHook;
using SharpHook.Data;
using SharpHook.Simulation;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace DSAMVVM.Core.Services.Search
{
    /// <summary>
    /// Manages global system keyboard hooks to trigger quick search shortcuts (e.g., double-tap modifier keys).
    /// </summary>
    public partial class QuickSearchService : IQuickSearchService
    {
        // After simulating Ctrl+C, poll until the source app writes the clipboard, up to this cap.
        // Nothing selected means the clipboard never changes, so that case waits the full cap.
        private const int ClipboardPollIntervalMs = 15;
        private const int ClipboardTimeoutMs = 300;

        [LibraryImport("user32.dll")]
        private static partial uint GetClipboardSequenceNumber();

        private readonly TaskPoolGlobalHook _hook;
        private readonly EventSimulator _simulator;

        private QuickSearchSettings _settings = new();
        private long _lastPressTime;
        private bool _isTriggerKeyDown;
        private bool _isCapturing;

        /// <summary>
        /// Occurs when the global quick search shortcut sequence is activated by the user.
        /// </summary>
        public event EventHandler<string>? QuickSearchTriggered;

        public QuickSearchService()
        {
            _hook = new TaskPoolGlobalHook();
            _simulator = EventSimulator.Create("Desktop Support App");

            _hook.KeyPressed += OnKeyPressed;
            _hook.KeyReleased += OnKeyReleased;
        }

        /// <summary>
        /// Applies trigger keycodes and activation preferences for global keyboard interception.
        /// </summary>
        public void Configure(QuickSearchSettings settings)
        {
            _settings = settings;

            if (_settings.Enabled && !_hook.IsRunning)
            {
                Start();
            }
            //Commenting out stopping behavior. Causes ObjectDisposedException when the user tries to re-enable
            // Hook is lightweight and doesn't consume much resources when running
            /*else if (!_settings.Enabled && _hook.IsRunning)
                Stop();
        */
        }

        public void Start() => _hook.RunAsync();

        public void Stop() => _hook.Dispose();

        private void OnKeyPressed(object? sender, KeyboardHookEventArgs e)
        {
            if (!_settings.Enabled) return;

            if (e.Data.KeyCode != _settings.ModifierKeyCode) return;
            if (_isTriggerKeyDown) return; // Prevent holding the key down from triggering it
            _isTriggerKeyDown = true;

            long currentTime = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            long diff = currentTime - _lastPressTime;

            // Use the configured double-tap threshold (>50ms prevents mechanical switch bounce)
            if (diff > 50 && diff < _settings.DoubleTapThresholdMs)
            {
                _lastPressTime = 0;
                ExecuteCapture();
            }
            else
            {
                _lastPressTime = currentTime;
            }
        }

        private void OnKeyReleased(object? sender, KeyboardHookEventArgs e)
        {
            if (e.Data.KeyCode == _settings.ModifierKeyCode)
            {
                _isTriggerKeyDown = false;
            }
        }

        private void ExecuteCapture()
        {
            // Runs on a SharpHook pool thread: anything thrown here is unobserved and would crash the process.
            // During shutdown Application.Current can be null or its dispatcher already stopped.
            var dispatcher = Application.Current?.Dispatcher;
            if (dispatcher is null || dispatcher.HasShutdownStarted) return;

            dispatcher.BeginInvoke(new Action(async void () =>
            {
                // UI thread only, so a plain bool is safe. A second double-tap during the clipboard wait would
                // otherwise send another Ctrl+C, possibly into the overlay the first capture just opened.
                if (_isCapturing) return;
                _isCapturing = true;

                string capturedText = string.Empty;

                try
                {
                    uint sequenceBefore = GetClipboardSequenceNumber();

                    // 1. Explicitly release the user's custom trigger key so it doesn't interfere
                    _simulator.SimulateKeyRelease(_settings.ModifierKeyCode);

                    // 2. ALWAYS fire a hardcoded LeftControl + C to copy the text to the clipboard
                    _simulator.SimulateKeyPress(KeyCode.VcLeftControl);
                    _simulator.SimulateKeyPress(KeyCode.VcC);
                    _simulator.SimulateKeyRelease(KeyCode.VcC);
                    _simulator.SimulateKeyRelease(KeyCode.VcLeftControl);

                    // 3. Wait for the source app to write the clipboard (returns as soon as it changes)
                    var wait = Stopwatch.StartNew();
                    bool changed = false;
                    while (wait.ElapsedMilliseconds < ClipboardTimeoutMs)
                    {
                        await Task.Delay(ClipboardPollIntervalMs);
                        if (GetClipboardSequenceNumber() == sequenceBefore) continue;
                        changed = true;
                        break;
                    }
                    Log.Debug("QuickSearch", $"Clipboard {(changed ? "updated" : "unchanged")} after {wait.ElapsedMilliseconds} ms");

                    capturedText = await ReadClipboardTextAsync();
                }
                catch (Exception ex)
                {
                    // Overlay still opens, just with an empty search box
                    Log.Warn("QuickSearch", $"Clipboard access failed: {ex.Message}");
                }
                finally
                {
                    _isCapturing = false;
                    try
                    {
                        QuickSearchTriggered?.Invoke(this, capturedText);
                    }
                    catch (Exception ex)
                    {
                        // async void lambda: an escaping exception would crash the process
                        Log.Error("QuickSearch", $"Failed to open quick search overlay: {ex.Message}", ex);
                    }
                }
            }));
        }

        /// <summary>
        /// Reads clipboard text, retrying once: right after the sequence number changes, the source app
        /// may still hold the clipboard open, which makes the read throw.
        /// </summary>
        private static async Task<string> ReadClipboardTextAsync()
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    return Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                }
                catch (COMException) when (attempt == 0)
                {
                    await Task.Delay(ClipboardPollIntervalMs);
                }
            }
        }
    }
}
