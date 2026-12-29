using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace Headroom
{
    internal static class Program
    {
        private static Mutex _mutex;

        [STAThread]
        private static void Main(string[] args)
        {
            bool createdNew = true;
            try
            {
                _mutex = new Mutex(true, "Local\\Headroom_SingleInstance_v1", out createdNew);
            }
            catch { createdNew = true; }
            if (!createdNew)
            {
                MessageBox.Show("Headroom is already running.\n\nLook for the green Headroom icon in the notification area near the clock.", "Headroom", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Headroom", "logs");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "headroom.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  UI error: " + e.Exception + Environment.NewLine);
                }
                catch { }
                MessageBox.Show("Headroom hit an unexpected problem.\n\n" + e.Exception.Message + "\n\nYour parked apps are saved. Restart Headroom if the window stops responding.", "Headroom", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e)
            {
                try
                {
                    string dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Headroom", "logs");
                    Directory.CreateDirectory(dir);
                    File.AppendAllText(Path.Combine(dir, "headroom.log"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  Fatal error: " + e.ExceptionObject + Environment.NewLine);
                }
                catch { }
            };

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string uiDir = Environment.GetEnvironmentVariable("HEADROOM_UI_DIR");
            if (string.IsNullOrEmpty(uiDir)) uiDir = Path.Combine(baseDir, "ui");
            if (!Directory.Exists(uiDir))
            {
                MessageBox.Show("Headroom could not find its interface folder:\n" + uiDir + "\n\nKeep the ui folder next to Headroom.exe.", "Headroom", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            try
            {
                Application.Run(new MainWindow(uiDir));
            }
            finally
            {
                try { if (_mutex != null) { _mutex.ReleaseMutex(); _mutex.Dispose(); } } catch { }
            }
        }
    }
}
