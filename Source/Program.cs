using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("StillMouse")]
[assembly: AssemblyProduct("StillMouse")]
[assembly: AssemblyDescription("Pause physical mouse and eViacam movement and resume with a switch press.")]
[assembly: AssemblyVersion("1.1.0.0")]
[assembly: AssemblyFileVersion("1.1.0.0")]

namespace StillMouse
{
    internal sealed class Preferences
    {
        readonly string file;
        internal bool Verified;
        internal int Corner = 3; // bottom right
        // Fraction of available travel on each axis. Never persist the size.
        internal const int Range = 1000000;
        internal Point? Position;

        internal Preferences(string name)
        {
            file = name;
            if (file == null) return;
            try
            {
                string[] fields = File.ReadAllLines(file);
                int n;
                if (fields.Length >= 2 && int.TryParse(fields[0], out n) && n >= 0 && n < 4)
                {
                    Corner = n;
                    Verified = fields[1] == "switch-tested-v1";
                    int x, y;
                    if (fields.Length == 4 && int.TryParse(fields[2], out x) && int.TryParse(fields[3], out y)
                        && x >= 0 && x <= Range && y >= 0 && y <= Range)
                        Position = new Point(x, y);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        internal void Save()
        {
            if (file == null) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string test = Verified ? "switch-tested-v1" : "test";
                File.WriteAllLines(file, Position.HasValue
                    ? new[] { Corner.ToString(), test, Position.Value.X.ToString(), Position.Value.Y.ToString() }
                    : new[] { Corner.ToString(), test });
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    internal static class Program
    {
#if STILLMOUSE_SMOKE
        // Private desktop checks must never signal the user's running copy.
        internal const string Signal = @"Local\StillMouse.Smoke.994052";
#else
        internal const string Signal = @"Local\StillMouse.Reopen.1.77d184c4";
#endif
        static StillWindow window;

        [STAThread]
        static int Main()
        {
            try
            {
                bool first;
                using (var reopen = new EventWaitHandle(false, EventResetMode.AutoReset, Signal, out first))
                {
                    if (!first) { reopen.Set(); return 0; }
                    Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
#if STILLMOUSE_SMOKE
                    var prefs = new Preferences(null) { Verified = true };
#else
                    string root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                    var prefs = new Preferences(Path.Combine(root, "StillMouse", "settings.txt"));
#endif
                    using (window = new StillWindow(reopen, prefs, () => new MouseHook()))
                    {
                        try { Application.Run(window); }
                        finally { window.ReleaseMouse(); }
                    }
                }
                return 0;
            }
            catch (Exception error)
            {
                if (window != null) window.ReleaseMouse();
                MessageBox.Show("StillMouse could not keep running. Mouse control has been released.\n\n" +
                    error.Message, "StillMouse", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 1;
            }
        }
    }
}
