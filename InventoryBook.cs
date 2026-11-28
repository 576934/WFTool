using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace RelicInfo {
    // A checksummed journal. Each line is one undoable operation; undo removes
    // a whole line, so both quantities and event reservations are rolled back.
    public sealed class InventoryBook {
        static readonly Regex Slug = new Regex(@"\A[a-z0-9_]+\z");
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        const string Header = "RelicInfoInventory/1 ";
        readonly string path;
        readonly object gate = new object();
        sealed class State {
            public readonly Dictionary<string,int> Counts = new Dictionary<string,int>(StringComparer.Ordinal);
            public readonly HashSet<string> Scanned = new HashSet<string>(StringComparer.Ordinal);
            public readonly HashSet<string> Claimed = new HashSet<string>(StringComparer.Ordinal);
            public readonly List<string> Log = new List<string>();
        }
        public InventoryBook() : this(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "inventory-v1.txt")) {}
        public InventoryBook(string path) { this.path = Path.GetFullPath(path); Load(); }
        static void CheckSlug(string slug) {
            if (slug == null || !Slug.IsMatch(slug)) throw new ArgumentException("Invalid inventory slug", "slug");
        }
        static string Hash(string body) {
            using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(Utf8.GetBytes(body)));
        }
        State Load() {
            var state = new State(); string data;
            try {
                using (var f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (var r = new StreamReader(f, Utf8, false)) data = r.ReadToEnd();
            } catch (FileNotFoundException) { return state; }
              catch (DirectoryNotFoundException) { return state; }
              catch (DecoderFallbackException e) { throw new InvalidDataException("Invalid inventory encoding", e); }
            int nl = data.IndexOf('\n');
            if (nl < 0) throw new InvalidDataException("Missing inventory header");
            string body = data.Substring(nl + 1);
            if (data.Substring(0, nl) != Header + Hash(body)) throw new InvalidDataException("Inventory checksum mismatch");
            if (body.Length == 0) return state;
            foreach (string line in body.Split('\n')) {
                string[] t = line.Split('\t');
                bool keyed = t[0] == "I";
                if ((!keyed && t[0] == "S" && t.Length >= 3 && t.Length % 2 == 1) ||
                    (keyed && t.Length >= 2 && t.Length % 2 == 0 && t[1].Length > 0 && state.Scanned.Add(t[1]))) {
                    var seen = new HashSet<string>();
                    for (int i = keyed ? 2 : 1; i < t.Length; i += 2) {
                        int n;
                        if (!Slug.IsMatch(t[i]) || !seen.Add(t[i]) || !Int32.TryParse(t[i+1], NumberStyles.None, CultureInfo.InvariantCulture, out n))
                            throw new InvalidDataException("Invalid inventory scan record");
                        state.Counts[t[i]] = n;
                    }
                } else if (t.Length == 3 && t[0] == "C" && Slug.IsMatch(t[2]) && t[1].Length > 0 && state.Claimed.Add(t[1])) {
                    int n; state.Counts.TryGetValue(t[2], out n);
                    if (n == Int32.MaxValue) throw new InvalidDataException("Inventory quantity overflow");
                    state.Counts[t[2]] = n + 1;
                } else throw new InvalidDataException("Invalid inventory record");
                state.Log.Add(line);
            }
            return state;
        }
        public Dictionary<string,int> Snapshot() { lock (gate) return Load().Counts; }
        bool Update(Func<State,bool> change) {
            lock (gate) {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                // Serialize independent instances/processes too. Never delete the
                // lock file: closing the exclusively held handle releases it.
                using (var lease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None)) {
                    var s = Load(); if (!change(s)) return false;
                    string body = String.Join("\n", s.Log.ToArray());
                    byte[] data = Utf8.GetBytes(Header + Hash(body) + "\n" + body);
                    string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try {
                        using (var f = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                            f.Write(data, 0, data.Length); f.Flush(true);
                        }
                        if (File.Exists(path)) File.Replace(temp, path, null); else File.Move(temp, path);
                    } finally { if (File.Exists(temp)) File.Delete(temp); }
                    return true;
                }
            }
        }
        public bool ApplyScan(IEnumerable<KeyValuePair<string,int>> rows) {
            return ApplyScanCore(null, rows);
        }
        public bool ApplyScan(string scanId, IEnumerable<KeyValuePair<string,int>> rows) {
            if (String.IsNullOrWhiteSpace(scanId)) throw new ArgumentException("Missing scan ID", "scanId");
            return ApplyScanCore(Convert.ToBase64String(Utf8.GetBytes(scanId)), rows);
        }
        bool ApplyScanCore(string id, IEnumerable<KeyValuePair<string,int>> rows) {
            if (rows == null) throw new ArgumentNullException("rows");
            var batch = new SortedDictionary<string,int>(StringComparer.Ordinal);
            foreach (var row in rows) {
                CheckSlug(row.Key);
                if (row.Value < 0) throw new ArgumentOutOfRangeException("rows", "Negative inventory count");
                int old;
                if (batch.TryGetValue(row.Key, out old) && old != row.Value) throw new ArgumentException("Conflicting counts for " + row.Key, "rows");
                batch[row.Key] = row.Value;
            }
            return Update(delegate(State s) {
                if (batch.Count == 0 || (id != null && s.Scanned.Contains(id))) return false;
                var record = new StringBuilder(id == null ? "S" : "I\t" + id);
                foreach (var row in batch) {
                    int old; if (s.Counts.TryGetValue(row.Key, out old) && old == row.Value) continue;
                    record.Append('\t').Append(row.Key).Append('\t').Append(row.Value.ToString(CultureInfo.InvariantCulture));
                }
                if (record.Length == 1) return false;
                s.Log.Add(record.ToString()); return true;
            });
        }
        // Compare and set under the journal's inter-process lease; the scan ID survives restart.
        public bool TryApplyAudit(string auditId, string slug, int expected, int actual) {
            if (String.IsNullOrWhiteSpace(auditId)) throw new ArgumentException("Missing audit ID", "auditId");
            CheckSlug(slug);
            if (expected < 0) throw new ArgumentOutOfRangeException("expected");
            if (actual < 0) throw new ArgumentOutOfRangeException("actual");
            string id = Convert.ToBase64String(Utf8.GetBytes(auditId));
            return Update(delegate(State s) {
                int count; s.Counts.TryGetValue(slug, out count);
                if (s.Scanned.Contains(id) || count != expected) return false;
                s.Log.Add("I\t" + id + "\t" + slug + "\t" + actual.ToString(CultureInfo.InvariantCulture));
                return true;
            });
        }
        public bool TryClaim(string eventId, string slug) {
            if (String.IsNullOrWhiteSpace(eventId)) throw new ArgumentException("Missing event ID", "eventId");
            CheckSlug(slug);
            string id = Convert.ToBase64String(Utf8.GetBytes(eventId));
            return Update(delegate(State s) {
                if (s.Claimed.Contains(id)) return false;
                int n; if (s.Counts.TryGetValue(slug, out n) && n == Int32.MaxValue) throw new OverflowException("Inventory quantity overflow");
                s.Log.Add("C\t" + id + "\t" + slug); return true;
            });
        }
        public bool Undo() {
            return Update(delegate(State s) {
                if (s.Log.Count == 0) return false;
                s.Log.RemoveAt(s.Log.Count - 1); return true;
            });
        }
    }
}
