
using Project1.UI.Controls.Commands;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Project1.UI.Controls
{
    public class Project1UIKeyboardInput : Control
    {
        public string Placeholder
        {
            get { return (string)GetValue(PlaceholderProperty); }
            set { SetValue(PlaceholderProperty, value); }
        }

        public static readonly DependencyProperty PlaceholderProperty =
            DependencyProperty.Register("Placeholder", typeof(string), typeof(Project1UIKeyboardInput), new PropertyMetadata(""));

        public string KeyText
        {
            get { return (string)GetValue(KeyTextProperty); }
            set { SetValue(KeyTextProperty, value); }
        }

        public static readonly DependencyProperty KeyTextProperty =
            DependencyProperty.Register("KeyText", typeof(string), typeof(Project1UIKeyboardInput), new PropertyMetadata(""));
        public Project1UIKeyboardInput()
        {
            this.DefaultStyleKey = typeof(Project1UIKeyboardInput);
            this.CommandBindings.Add(new CommandBinding(Project1UIInputCommands.ClearTextCommand, OnClearTextCommand));

        }

        private void OnClearTextCommand(object sender, ExecutedRoutedEventArgs e)
        {
            SetCurrentValue(KeyTextProperty, string.Empty);
        }

        protected override void OnMouseDown(MouseButtonEventArgs e)
        {
            base.OnMouseDown(e);
            Focus();
        }
        protected override void OnPreviewKeyDown(KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            var modifiers = e.KeyboardDevice.Modifiers;
            if (key == Key.Tab && (modifiers == ModifierKeys.None || modifiers == ModifierKeys.Shift))
            {
                return;
            }

            e.Handled = true;
            if (IsShortcutKey(key) && (modifiers & ModifierKeys.Windows) == 0)
            {
                SetCurrentValue(KeyTextProperty, FormatShortcut(key, modifiers));
            }
        }

        public static bool IsShortcutKey(Key key)
        {
            return key != Key.None && key != Key.System && key != Key.LeftCtrl && key != Key.RightCtrl &&
                key != Key.LeftShift && key != Key.RightShift && key != Key.LeftAlt && key != Key.RightAlt &&
                key != Key.LWin && key != Key.RWin && key != Key.ImeProcessed && key != Key.DeadCharProcessed &&
                KeyInterop.VirtualKeyFromKey(key) != 0;
        }

        public static string FormatShortcut(Key key, ModifierKeys modifiers)
        {
            return ((modifiers & ModifierKeys.Control) != 0 ? "CTRL + " : "") +
                ((modifiers & ModifierKeys.Shift) != 0 ? "SHIFT + " : "") +
                ((modifiers & ModifierKeys.Alt) != 0 ? "ALT + " : "") + key;
        }
    }
}
