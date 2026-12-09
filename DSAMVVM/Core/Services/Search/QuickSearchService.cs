using DSAMVVM.Core.Logging;
using DSAMVVM.MVVM.Model.Config;
using SharpHook;
using SharpHook.Data;
using SharpHook.Simulation;
using System.Windows;

namespace DSAMVVM.Core.Services.Search
{
    /// <summary>
    /// Manages global system keyboard hooks to trigger quick search shortcuts (e.g., double-tap modifier keys).
    /// </summary>
    public class QuickSearchService : IQuickSearchService
    {
        private readonly TaskPoolGlobalHook _hook;
        private readonly EventSimulator _simulator;

        private QuickSearchSettings _settings = new();
        private long _lastPressTime;
        private bool _isTriggerKeyDown;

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
            Application.Current.Dispatcher.BeginInvoke(new Action(async void () =>
            {
                string capturedText = string.Empty;

                try
                {
                    // 1. Explicitly release the user's custom trigger key so it doesn't interfere
                    _simulator.SimulateKeyRelease(_settings.ModifierKeyCode);

                    // 2. ALWAYS fire a hardcoded LeftControl + C to copy the text to the clipboard
                    _simulator.SimulateKeyPress(KeyCode.VcLeftControl);
                    _simulator.SimulateKeyPress(KeyCode.VcC);
                    _simulator.SimulateKeyRelease(KeyCode.VcC);
                    _simulator.SimulateKeyRelease(KeyCode.VcLeftControl);

                    await Task.Delay(150); // Wait for Windows to write to clipboard

                    if (Clipboard.ContainsText())
                    {
                        capturedText = Clipboard.GetText();
                    }
                }
                catch (Exception ex)
                {
                    System.Diagnostics.Debug.WriteLine($"Clipboard access failed: {ex.Message}");
                }
                finally
                {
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
    }
}
