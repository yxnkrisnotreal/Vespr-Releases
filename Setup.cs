using System;
using System.IO;
using System.Diagnostics;
using System.Reflection;
using System.Windows.Forms;
using Microsoft.Win32;

static class Setup {
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\Yxrvis";
    static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"Programs\Yxrvis");
    static readonly string App = Path.Combine(Root, "Vespr.exe");
    static readonly string Uninstaller = Path.Combine(Root, "Vespr-Setup.exe");
    static readonly string Shortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Vespr.lnk");
    static void RemoveLegacyFiles() {
        File.Delete(Path.Combine(Root,"Vesper.exe"));
        File.Delete(Path.Combine(Root,"Vesper-Setup.exe"));
        File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Vesper.lnk"));
        File.Delete(Path.Combine(Root,"Yxrvis.exe"));
        File.Delete(Path.Combine(Root,"Yxrvis-Setup.exe"));
        File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs),"Yxrvis.lnk"));
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            if (args.Length == 2 && args[0] == "/remove") {
                try { using (var parent = Process.GetProcessById(Int32.Parse(args[1]))) parent.WaitForExit(); }
                catch (ArgumentException) {}
                File.Delete(App);
                File.Delete(Uninstaller);
                File.Delete(Shortcut);
                RemoveLegacyFiles();
                Registry.CurrentUser.DeleteSubKeyTree(Key, false);
                if (Directory.Exists(Root) && Directory.GetFileSystemEntries(Root).Length == 0) Directory.Delete(Root);
                MessageBox.Show("Vespr was uninstalled. Your notes, tasks, reminders, and model files are still saved.", "Vespr");
                return 0;
            }
            if (args.Length == 1 && args[0] == "/uninstall") {
                if (MessageBox.Show("Uninstall Vespr?", "Vespr", MessageBoxButtons.YesNo) != DialogResult.Yes) return 0;
                string temp = Path.Combine(Path.GetTempPath(), "Vespr-Uninstall-" + Guid.NewGuid().ToString("N") + ".exe");
                File.Copy(Assembly.GetExecutingAssembly().Location, temp);
                Process.Start(temp, "/remove " + Process.GetCurrentProcess().Id);
                return 0;
            }
            if (MessageBox.Show("Install Vespr for your Windows account?", "Vespr Setup", MessageBoxButtons.YesNo) != DialogResult.Yes) return 0;
            Directory.CreateDirectory(Root);
            string stage = App + ".new";
            using (var payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("Vespr.exe"))
            using (var file = File.Create(stage)) payload.CopyTo(file);
            if (File.Exists(App)) File.Replace(stage, App, null);
            else File.Move(stage, App);
            string current = Assembly.GetExecutingAssembly().Location;
            if (!String.Equals(current, Uninstaller, StringComparison.OrdinalIgnoreCase)) File.Copy(current, Uninstaller, true);
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell"));
            dynamic link = shell.CreateShortcut(Shortcut);
            link.TargetPath = App;
            link.WorkingDirectory = Root;
            link.Save();
            using (var entry = Registry.CurrentUser.CreateSubKey(Key)) {
                entry.SetValue("DisplayName", "Vespr");
                entry.SetValue("DisplayVersion", AssemblyName.GetAssemblyName(App).Version.ToString(3));
                entry.SetValue("InstallLocation", Root);
                entry.SetValue("DisplayIcon", App);
                entry.SetValue("UninstallString", "\"" + Uninstaller + "\" /uninstall");
                entry.SetValue("NoModify", 1);
                entry.SetValue("NoRepair", 1);
            }
            try {RemoveLegacyFiles();}
            catch(IOException) {MessageBox.Show("Close the previous version and run Vespr Setup again to finish removing its old shortcut and program files.","Vespr Setup");}
            if (MessageBox.Show("Vespr is installed. Open it now?", "Vespr Setup", MessageBoxButtons.YesNo) == DialogResult.Yes)
                Process.Start(App);
            return 0;
        } catch (Exception error) {
            MessageBox.Show(error.GetBaseException().Message, "Vespr Setup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
    }
}
