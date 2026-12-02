using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;

namespace Yxrvis {
    internal static class WindowsUpdate {
        const string Repository = "yxnkrisnotreal/Vespr-Releases";
        const string AssetName = "Vespr.exe";
        const int MaxPackageBytes = 32 * 1024 * 1024;
        static readonly Assembly AppAssembly = typeof(WindowsUpdate).Assembly;
        internal static Version Current { get { return AppAssembly.GetName().Version; } }
        internal static string DisplayVersion { get { return Current.ToString(3); } }

        public sealed class Release {
            public string tag_name { get; set; }
            public bool draft { get; set; }
            public bool prerelease { get; set; }
            public Asset[] assets { get; set; }
        }
        public sealed class Asset {
            public string name { get; set; }
            public string digest { get; set; }
            public long size { get; set; }
        }

        static HttpClient Client(bool redirects) {
            var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirects, UseCookies = false, UseDefaultCredentials = false });
            client.Timeout = TimeSpan.FromSeconds(45);
            client.MaxResponseContentBufferSize = redirects ? MaxPackageBytes : 1024 * 1024;
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Vespr/" + DisplayVersion);
            return client;
        }

        internal static async Task<Release> Check() {
            string endpoint = "repos/" + Repository + "/releases/latest";
            string json;
            using (var http = Client(false))
                json = await http.GetStringAsync("https://api.github.com/" + endpoint);
            var release = new JavaScriptSerializer().Deserialize<Release>(json);
            if (release == null || release.draft || release.prerelease ||
                !Regex.IsMatch(release.tag_name ?? "", @"\Av[0-9]+\.[0-9]+\.[0-9]+\z"))
                throw new InvalidDataException("GitHub did not return a supported Vespr release.");
            return Version.Parse(release.tag_name.Substring(1) + ".0") > Current ? release : null;
        }

        internal static async Task<string> Prepare(Release release) {
            Asset asset = Array.Find(release.assets ?? new Asset[0], a => a != null && a.name == AssetName);
            if (asset == null || asset.size <= 0 || asset.size > MaxPackageBytes ||
                !Regex.IsMatch(asset.digest ?? "", @"\Asha256:[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("This release does not have a verifiable Windows update.");
            byte[] data;
            using (var http = Client(true)) {
                data = await http.GetByteArrayAsync("https://github.com/" + Repository + "/releases/download/" +
                    release.tag_name + "/" + AssetName);
            }
            using (var sha = SHA256.Create()) {
                string digest = BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
                if (data.LongLength != asset.size || !String.Equals(digest, asset.digest.Substring(7), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download did not match the GitHub release checksum.");
            }
            string folder = Path.Combine(Path.GetTempPath(), "VesprUpdate-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try {
                string payload = Path.Combine(folder, AssetName);
                File.WriteAllBytes(payload, data);
                if (AssemblyName.GetAssemblyName(payload).Version != Version.Parse(release.tag_name.Substring(1) + ".0"))
                    throw new InvalidDataException("The downloaded app version does not match the release tag.");
                string helper = Path.Combine(folder, "VesprUpdate.exe");
                File.Copy(AppAssembly.Location, helper);
                return helper;
            } catch {
                Directory.Delete(folder, true);
                throw;
            }
        }

        internal static void Apply(string target, int parentId, long parentStart, bool restart) {
            string folder = Path.GetDirectoryName(AppAssembly.Location);
            string payload = Path.Combine(folder, AssetName);
            Process parent;
            try { parent = Process.GetProcessById(parentId); }
            catch (ArgumentException) { parent = null; }
            if (parent != null) {
                using (parent) {
                    if (parent.StartTime.ToUniversalTime().Ticks == parentStart && !parent.WaitForExit(30000))
                        throw new IOException("Vespr is still open. Close it and try the update again.");
                }
            }

            if (AssemblyName.GetAssemblyName(target).Version != Current ||
                AssemblyName.GetAssemblyName(payload).Version <= Current)
                throw new InvalidDataException("The installed version changed before the update could start.");

            string stage = target + "." + Guid.NewGuid().ToString("N") + ".new";
            string backup = stage + ".bak";
            try {
                File.Copy(payload, stage);
                File.Replace(stage, target, backup);
                try {
                    if (restart) Process.Start(new ProcessStartInfo(target) {
                        WorkingDirectory = Path.GetDirectoryName(target), UseShellExecute = false
                    }).Dispose();
                } catch {
                    File.Replace(backup, target, null);
                    throw;
                }
            } finally {
                if (File.Exists(stage)) File.Delete(stage);
            }
            TryDelete(backup);
            TryDelete(payload);
        }

        static void TryDelete(string path) {
            try { File.Delete(path); }
            catch (IOException) {}
            catch (UnauthorizedAccessException) {}
        }
    }

    internal sealed partial class Desktop {
        bool checkingForUpdate;
        string updateStatus;

        string pendingUpdate;

        async void CheckForUpdate() {
            if (checkingForUpdate || pendingUpdate != null) return;
            checkingForUpdate = true;
            updateStatus = "Checking GitHub…";
            if (page == "Model") Show(page);
            string helper = null;
            try {
                var release = await WindowsUpdate.Check();
                if (closing) return;
                if (release == null) {
                    updateStatus = "You’re running the latest version.";
                    return;
                }
                updateStatus = "Downloading update…";
                if (page == "Model") Show(page);
                helper = await WindowsUpdate.Prepare(release);
                if (closing) return;
                pendingUpdate = helper;
                helper = null;
                updateStatus = "Vespr " + release.tag_name + " will install when you close the app.";
            } catch (Exception error) {
                updateStatus = "Update failed. " + error.GetBaseException().Message;
            } finally {
                if (helper != null) {
                    try { Directory.Delete(Path.GetDirectoryName(helper), true); }
                    catch (IOException) {}
                    catch (UnauthorizedAccessException) {}
                }
                checkingForUpdate = false;
                if (!closing && page == "Model") Show(page);
            }
        }

        void ApplyPendingUpdate() {
            if (pendingUpdate == null) return;
            using (var process = Process.GetCurrentProcess()) {
                string args = "--update-on-exit " + process.Id + " " + process.StartTime.ToUniversalTime().Ticks +
                    " \"" + typeof(WindowsUpdate).Assembly.Location + "\"";
                try {
                    Process.Start(new ProcessStartInfo(pendingUpdate, args) { UseShellExecute = false }).Dispose();
                } catch (System.ComponentModel.Win32Exception error) {
                    MessageBox.Show(error.Message, "Vespr update failed");
                }
            }
        }

        void UpdateSettings() {
            var panel = new StackPanel();
            Add(panel, UI.Text("Updates", 16, UI.Ink, true), 6);
            Add(panel, UI.Text("Vespr " + WindowsUpdate.DisplayVersion, 13, UI.Soft), 8);
            var check = UI.Button("Check for updates", CheckForUpdate);
            check.IsEnabled = !checkingForUpdate && pendingUpdate == null;
            Add(panel, check);
            if (!String.IsNullOrEmpty(updateStatus)) Add(panel, UI.Text(updateStatus, 13, UI.Soft));
            Add(body, UI.Card(panel, new Thickness(18)), 16);
        }
    }
}
