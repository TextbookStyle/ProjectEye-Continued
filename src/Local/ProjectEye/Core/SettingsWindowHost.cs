using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using ProjectEye.ViewModels;
using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace ProjectEye.Core
{
    internal sealed class SettingsWindowHost : IDisposable
    {
        private Process process;
        private NamedPipeServerStream pipe;
#if DEBUG
        internal Task<int> SmokeCompletion { get; private set; }
#endif

        internal bool Show(Action fallback, bool showWelcome)
        {
            if (process != null && !process.HasExited)
            {
                process.Refresh();
                var window = process.MainWindowHandle;
                if (window != IntPtr.Zero)
                {
                    if (IsIconic(window)) ShowWindowAsync(window, 9);
                    SetForegroundWindow(window);
                }
                return true;
            }

            Dispose();
            var baseDirectory = AppDomain.CurrentDomain.BaseDirectory;
            string executable = Path.Combine(baseDirectory, "Settings", "ProjectEye.Settings.exe");
            if (!Environment.Is64BitOperatingSystem || !File.Exists(executable))
            {
                return false;
            }

            try
            {
                string pipeName = "ProjectEye.Settings." + Guid.NewGuid().ToString("N");
                var security = new PipeSecurity();
                security.SetAccessRuleProtection(true, false);
                using (var identity = WindowsIdentity.GetCurrent())
                {
                    security.AddAccessRule(new PipeAccessRule(identity.User, PipeAccessRights.FullControl, AccessControlType.Allow));
                }
                var connection = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 4096, 4096, security);
                pipe = connection;
                var dispatcher = Application.Current.Dispatcher;
                var settings = new SettingsWindowSession((OptionsViewModel)WindowManager.GetCreateViewModel("OptionsWindow"), showWelcome);
                string arguments = pipeName;
#if DEBUG
                var smokeCompletion = new TaskCompletionSource<int>();
                SmokeCompletion = smokeCompletion.Task;
                if (Environment.GetEnvironmentVariable("PROJECTEYE_WINUI_SMOKE") == "1") arguments += " --smoke";
#endif
                process = Process.Start(new ProcessStartInfo(executable, arguments)
                {
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    WorkingDirectory = Path.GetDirectoryName(executable)
                });
                if (process == null)
                {
                    Dispose();
                    return false;
                }

                Process started = process;
                started.ErrorDataReceived += (sender, args) =>
                {
                    if (!string.IsNullOrWhiteSpace(args.Data)) LogHelper.Warning(args.Data);
                };
                started.BeginErrorReadLine();
                bool ready = false;
                started.Exited += (sender, args) => dispatcher.BeginInvoke(new Action(() =>
                {
                    if (process != started) return;
                    int exitCode = started.ExitCode;
                    Dispose();
#if DEBUG
                    smokeCompletion.TrySetResult(exitCode);
#endif
                    if (!ready && !dispatcher.HasShutdownStarted)
                    {
                        LogHelper.Warning("WinUI settings exited before connecting. Exit code: " + exitCode);
                        fallback();
                    }

                }));
                started.EnableRaisingEvents = true;
                if (started.HasExited)
                {
                    Dispose();
                    return false;
                }
                Task.Run(() => Serve(connection, settings, dispatcher, () => ready = true));
                return true;
            }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is System.ComponentModel.Win32Exception || error is InvalidOperationException)
            {
                LogHelper.Warning(error.ToString());
                Dispose();
                return false;
            }
        }

        private static async Task Serve(NamedPipeServerStream connection, SettingsWindowSession settings,
            System.Windows.Threading.Dispatcher dispatcher, Action markReady)
        {
            try
            {
                await Task.Factory.FromAsync(connection.BeginWaitForConnection, connection.EndWaitForConnection, null);
                var encoding = new UTF8Encoding(false);
                using (var input = new StreamReader(connection, encoding, false, 4096, true))
                using (var output = new StreamWriter(connection, encoding, 4096, true) { AutoFlush = true })
                {
                    string line;
                    while ((line = await input.ReadLineAsync()) != null)
                    {
                        string response;
                        try
                        {
                            if (line.Length > 32768) throw new InvalidDataException("Settings request is too large.");
                            var request = JObject.Parse(line);
                            var operation = dispatcher.InvokeAsync(() =>
                            {
                                markReady();
                                return settings.Handle(request);
                            });
                            response = JsonConvert.SerializeObject(await operation.Task);
                        }
                        catch (Exception error) when (error is ArgumentException || error is InvalidDataException ||
                            error is InvalidOperationException || error is JsonException || error is FormatException ||
                            error is UnauthorizedAccessException || error is IOException)
                        {
                            LogHelper.Warning(error.ToString());
                            string message = await dispatcher.InvokeAsync(() => SettingsWindowSession.Text("SettingsSaveFailed")).Task;
                            response = JsonConvert.SerializeObject(new { Error = message });
                        }
                        await output.WriteLineAsync(response);
                    }
                }
            }
            catch (Exception error) when (error is IOException || error is OperationCanceledException || error is ObjectDisposedException)
            {
                if (!dispatcher.HasShutdownStarted && !(error is ObjectDisposedException)) LogHelper.Warning(error.ToString());
            }
            catch (Exception error)
            {
                LogHelper.Warning(error.ToString());
            }
            finally
            {
                connection.Dispose();
            }
        }

        public void Dispose()
        {
            pipe?.Dispose();
            pipe = null;
            if (process != null)
            {
                if (!process.HasExited) process.CloseMainWindow();
                process.Dispose();
                process = null;
            }
        }

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr window, int command);
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);
    }
}
