using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace McProfileStudio;

public partial class MainWindow
{
    private void EnablePreviewItemRemoval<T>(ComboBox combo, Action<T> remove, Predicate<T>? canRemove = null)
    {
        var style = new Style(typeof(ComboBoxItem), (Style)FindResource(typeof(ComboBoxItem)));
        style.Setters.Add(new Setter(FrameworkElement.TagProperty, new RemoveOptionCommand<T>(combo, remove, canRemove)));
        combo.ItemContainerStyle = style;
        combo.DropDownOpened += (_, _) => CommandManager.InvalidateRequerySuggested();
    }

    private sealed class RemoveOptionCommand<T>(ComboBox combo, Action<T> remove, Predicate<T>? canRemove) : ICommand
    {
        public event EventHandler? CanExecuteChanged
        {
            add => CommandManager.RequerySuggested += value;
            remove => CommandManager.RequerySuggested -= value;
        }

        public bool CanExecute(object? parameter) =>
            parameter is T item && combo.Items.Count > 1 && combo.Items.Contains(item) && (canRemove?.Invoke(item) ?? true);

        public void Execute(object? parameter)
        {
            if (parameter is not T item || !CanExecute(item)) return;
            combo.IsDropDownOpen = false;
            remove(item);
        }
    }

    private Button PreviewMore(string label, params (string Text, RoutedEventHandler Handler)[] commands)
    {
        var button = new Button { Content = "更多 ▾", ToolTip = label };
        AutomationProperties.SetName(button, label);
        var menu = new ContextMenu
        {
            Style = (Style)FindResource("PreviewActionMenu"),
            Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom
        };
        foreach (var (text, handler) in commands)
        {
            var item = new MenuItem { Header = text, Style = (Style)FindResource("PreviewActionMenuItem") };
            item.Click += handler;
            menu.Items.Add(item);
        }
        button.ContextMenu = menu;
        button.Click += (_, _) =>
        {
            menu.PlacementTarget = button;
            menu.IsOpen = true;
        };
        return button;
    }

    private Button PreviewMore(string label, params Button[] commands) =>
        PreviewMore(label, commands.Select(button => (button.Content?.ToString() ?? "", (RoutedEventHandler)((_, _) =>
            button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent, button))))).ToArray());
}
