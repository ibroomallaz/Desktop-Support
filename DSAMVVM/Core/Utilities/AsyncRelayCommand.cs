using System.Windows.Input;
using DSAMVVM.Core.Logging;

namespace DSAMVVM.Core.Utilities
{
    /// <summary>
    /// Implements <see cref="ICommand"/> for asynchronous handlers. Exceptions thrown by the handler are
    /// logged instead of escaping an <c>async void</c> context and crashing the process.
    /// </summary>
    public class AsyncRelayCommand(Func<object?, Task> execute, Func<object?, bool>? canExecute = null) : ICommand
    {
        private const string Tag = "AsyncRelayCommand";

        private readonly Func<object?, Task> _execute = execute ?? throw new ArgumentNullException(nameof(execute));

        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter)
        {
            return canExecute?.Invoke(parameter) ?? true;
        }

        public async void Execute(object? parameter)
        {
            try
            {
                await _execute(parameter);
            }
            catch (Exception ex)
            {
                Log.Error(Tag, $"Unhandled exception in async command: {ex.Message}", ex);
            }
        }
    }
}
