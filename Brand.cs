using System;
using System.IO;
using System.Reflection;
[assembly: AssemblyTitle("WfTool")]
[assembly: AssemblyProduct("WfTool")]
[assembly: AssemblyDescription("星际战甲遗物查价与部件仓库")]
[assembly: AssemblyVersion("1.7.8.0")]
[assembly: AssemblyFileVersion("1.7.8.0")]
namespace RelicInfo {
    internal static class UpgradeSettings {
        static readonly string[] Stores = { "inventory-v1.txt", "hotkey.txt", "market-catalog-v2.tsv" };
        internal static bool StorageError(Exception e) {
            return e is IOException || e is UnauthorizedAccessException || e is System.Security.SecurityException;
        }
        public static void ImportLegacy() {
            ImportLegacy(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppDomain.CurrentDomain.BaseDirectory);
        }
        // Kept for the original standalone migration fixture. Production always uses the overload above.
        internal static void ImportLegacy(string root) { ImportLegacy(root, Path.Combine(root, "WfTool")); }
        internal static void ImportLegacy(string root, string destination) {
            try {
                Directory.CreateDirectory(destination);
                string probe = Path.Combine(destination, ".wftool-" + Guid.NewGuid().ToString("N") + ".tmp");
                using (var f = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { f.WriteByte(0); f.Flush(true); }
                if (String.IsNullOrEmpty(root)) return; // No LocalAppData in this profile.
                foreach (string name in Stores) {
                    string target = Path.Combine(destination, name);
                    if (Directory.Exists(target)) throw new IOException("保存文件名已被文件夹占用：" + target);
                    foreach (string brand in new[] { "RelicInfo", "RelicLens" }) {
                        if (File.Exists(target)) break;
                        string source = Path.Combine(root, brand, name);
                        FileStream input;
                        try { input = File.OpenRead(source); }
                        catch (FileNotFoundException) { continue; }
                        catch (DirectoryNotFoundException) { continue; }
                        using (input) {
                            string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            try {
                                using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { input.CopyTo(f); f.Flush(true); }
                                File.SetLastWriteTimeUtc(temp, File.GetLastWriteTimeUtc(source)); // Keep cache freshness meaningful.
                                try { File.Move(temp, target); }
                                catch (IOException) { if (!File.Exists(target)) throw; } // Another instance won.
                            } finally { File.Delete(temp); }
                        }
                        break;
                    }
                }
            } catch (Exception e) {
                if (!StorageError(e)) throw;
                throw new IOException("无法准备程序目录或迁移旧数据。请检查旧文件的读取权限，并将程序放在可写文件夹后重试。未改用其他保存位置。程序目录：" + destination + "。" + e.Message, e);
            }
        }
    }

    internal enum DiagnosticEvent { Startup, Capture, Recognition, Market, Hotkey, Inventory, Storage, Shutdown }
    internal static class DiagnosticLog {
        const int MaxBytes = 64 * 1024;
        static readonly object Gate = new object();
        public static bool TryWrite(DiagnosticEvent kind, Exception failure, out string error) {
            return TryWrite(AppDomain.CurrentDomain.BaseDirectory, kind, failure, out error);
        }
        internal static bool TryWrite(string directory, DiagnosticEvent kind, Exception failure, out string error) {
            if (!Enum.IsDefined(typeof(DiagnosticEvent), kind)) throw new ArgumentOutOfRangeException("kind");
            error = null;
            string path = Path.Combine(directory, "diagnostic.log");
            var culture = System.Globalization.CultureInfo.InvariantCulture;
            byte[] line = System.Text.Encoding.ASCII.GetBytes(DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", culture) + " " + kind +
                (failure == null ? "" : " HRESULT=" + failure.HResult.ToString("X8", culture)) + "\r\n");
            try {
                lock (Gate) using (var lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None)) {
                    var current = new FileInfo(path);
                    if (current.Exists && current.Length > MaxBytes - line.Length) {
                        if (File.Exists(path + ".1")) File.Replace(path, path + ".1", null);
                        else File.Move(path, path + ".1");
                    }
                    using (var f = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read)) { f.Write(line, 0, line.Length); }
                }
                return true;
            } catch (Exception e) {
                if (!UpgradeSettings.StorageError(e)) throw;
                error = "诊断日志写入失败，请检查程序目录写入权限、文件占用及磁盘空间。未改用其他位置：" + e.Message;
                return false;
            }
        }
    }
}
