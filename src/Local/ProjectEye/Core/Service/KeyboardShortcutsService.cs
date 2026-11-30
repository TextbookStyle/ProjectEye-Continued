using Project1.UI.Controls;
using ProjectEye.ViewModels;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace ProjectEye.Core.Service
{
    public class KeyboardShortcutsService : IService
    {
        private const int WmHotKey = 0x0312;
        private const uint NoRepeat = 0x4000;
        private readonly Dictionary<string, Shortcut> shortcuts = new Dictionary<string, Shortcut>();
        private readonly Dictionary<int, Command> registered = new Dictionary<int, Command>();
        private HwndSource source;
        private bool listening;
        private int lastRegistrationId;

        private struct Shortcut
        {
            public Key Key;
            public ModifierKeys Modifiers;
            public Command Command;
        }

        public KeyboardShortcutsService(App app)
        {
            app.Exit += (sender, args) =>
            {
                StopListening();
                source?.Dispose();
                source = null;
            };
        }

        public void Init()
        {
        }

        public void SetBindings(string rest, Command restCommand, string skip, Command skipCommand)
        {
            Unregister();
            shortcuts.Clear();
            AddBinding(rest, restCommand);
            AddBinding(skip, skipCommand);
            if (listening)
            {
                Register();
            }
        }

        private void AddBinding(string text, Command command)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return;
            }

            var parts = text.Split('+');
            var modifiers = ModifierKeys.None;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                switch (parts[i].Trim().ToUpperInvariant())
                {
                    case "CTRL":
                    case "CONTROL":
                        modifiers |= ModifierKeys.Control;
                        break;
                    case "SHIFT":
                        modifiers |= ModifierKeys.Shift;
                        break;
                    case "ALT":
                        modifiers |= ModifierKeys.Alt;
                        break;
                    default:
                        return;
                }
            }

            if (Enum.TryParse(parts[parts.Length - 1].Trim(), true, out Key key) &&
                Enum.IsDefined(typeof(Key), key) && Project1UIKeyboardInput.IsShortcutKey(key))
            {
                shortcuts[Project1UIKeyboardInput.FormatShortcut(key, modifiers)] = new Shortcut
                {
                    Key = key,
                    Modifiers = modifiers,
                    Command = command
                };
            }
        }

        public void StartListening()
        {
            if (!listening)
            {
                listening = true;
                Register();
            }
        }

        public void StopListening()
        {
            listening = false;
            Unregister();
        }

        private void Register()
        {
            if (shortcuts.Count == 0)
            {
                return;
            }
            if (source == null)
            {
                source = new HwndSource(new HwndSourceParameters("ProjectEye shortcuts")
                {
                    ParentWindow = new IntPtr(-3) // HWND_MESSAGE
                });
                source.AddHook(WindowMessage);
            }

            foreach (var entry in shortcuts)
            {
                var shortcut = entry.Value;
                lastRegistrationId = lastRegistrationId % 0xbfff + 1;
                var id = lastRegistrationId;
                // The WPF Alt, Control and Shift flags match the Win32 flags.
                if (RegisterHotKey(source.Handle, id, (uint)shortcut.Modifiers | NoRepeat,
                    (uint)KeyInterop.VirtualKeyFromKey(shortcut.Key)))
                {
                    registered.Add(id, shortcut.Command);
                }
                else
                {
                    LogHelper.Warning($"Could not register shortcut {entry.Key} (Win32 error {Marshal.GetLastWin32Error()}).");
                }
            }
        }

        private void Unregister()
        {
            foreach (var id in registered.Keys)
            {
                UnregisterHotKey(source.Handle, id);
            }
            registered.Clear();
        }

        public bool Execute(KeyEventArgs args)
        {
            var key = args.Key == Key.System ? args.SystemKey : args.Key;
            var modifiers = args.KeyboardDevice.Modifiers;
            if (listening && (modifiers & ModifierKeys.Windows) == 0 &&
                shortcuts.TryGetValue(Project1UIKeyboardInput.FormatShortcut(key, modifiers), out var shortcut))
            {
                shortcut.Command.Execute(null);
                return true;
            }
            return false;
        }

        private IntPtr WindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message == WmHotKey && listening && registered.TryGetValue(wParam.ToInt32(), out var command))
            {
                handled = true;
                command.Execute(null);
            }
            return IntPtr.Zero;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint virtualKey);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    }
}
