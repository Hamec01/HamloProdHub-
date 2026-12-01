using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;

namespace HamloHub
{
    public class RepoDef { public string id, name, url, branch; }
    public class ProductDef
    {
        public string id, name, about, repo, source, build, preTarget, target, artefact, needsConfigured, needsRepo;
        public string versionFile, versionRegex, versionLabelRegex;
        public string appId, docs;      // client installer: Windows AppId (never change once shipped), docs folder in the repo
        public bool ownInstaller;       // released with its own installer, not by the hub (HPDG, HPDG 808)
        public List<string> paths = new List<string>(), defines = new List<string>(), replaces = new List<string>();
        public string Bundle { get { return Path.GetFileName(artefact); } }
    }
    public class Catalog { public List<RepoDef> repos = new List<RepoDef>(); public List<ProductDef> products = new List<ProductDef>(); }

    public class BuildReceipt { public string fingerprint, commit, sha, version, date; public bool dirty; }
    public class State
    {
        public string dest;
        public Dictionary<string, BuildReceipt> builds = new Dictionary<string, BuildReceipt>();
    }

    public class RepoStatus
    {
        public bool exists; public string branch = "", commit = "", subject = "", when = "", error = "";
        public int behind, ahead, dirty;
    }
    public class ProductStatus
    {
        public string sourceVersion = "", installedVersion = "", installedSha = "", installedDate = "";
        public string fingerprint = "", builtSha = "", builtVersion = "";
        public bool hasSource, built, sourceChanged, installed, upToDate, dirty;
        public List<string> otherCopies = new List<string>();
        public int backups;
    }

    public class HubException : Exception { public HubException(string m) : base(m) { } }

    public static class Env
    {
        public static string HubDir, Root, DataDir;
        public static Catalog Catalog; public static State State;
        public static JavaScriptSerializer Json() { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }; }
        public static string SystemVst3
        {
            get
            {
                var c = Environment.GetEnvironmentVariable("CommonProgramW6432");
                if (string.IsNullOrEmpty(c)) c = Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles);
                return Path.Combine(c, "VST3");
            }
        }
        public static string UserVst3 { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Common", "VST3"); } }
        public static string Dest { get { return string.IsNullOrEmpty(State.dest) ? SystemVst3 : State.dest; } }
        public static string BuildRoot { get { return Path.Combine(Root, "_build"); } }
        public static string OutRoot { get { return Path.Combine(Root, "_vst3"); } }
        public static string BackupRoot { get { return Path.Combine(Root, "_backup"); } }
        public static string LogRoot { get { return Path.Combine(DataDir, "logs"); } }

        public static void Load()
        {
            HubDir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
            Root = FindRoot();
            DataDir = Path.Combine(HubDir, "data");
            Directory.CreateDirectory(DataDir); Directory.CreateDirectory(LogRoot);
            Catalog = Json().Deserialize<Catalog>(File.ReadAllText(Path.Combine(HubDir, "hub.json"), Encoding.UTF8));
            State = new State();
            var f = Path.Combine(DataDir, "state.json");
            if (File.Exists(f))
                try { State = Json().Deserialize<State>(File.ReadAllText(f, Encoding.UTF8)) ?? new State(); }
                catch { File.Copy(f, f + ".broken", true); }
            if (State.builds == null) State.builds = new Dictionary<string, BuildReceipt>();
        }
        // Sources live next to the hub folder; a hub cloned into some unrelated folder keeps them inside itself.
        static string FindRoot()
        {
            var parent = Path.GetDirectoryName(HubDir);
            return parent != null && Path.GetFileName(HubDir).Equals("HUB", StringComparison.OrdinalIgnoreCase) ? parent : HubDir;
        }
        static readonly object saveLock = new object();
        public static void Save()
        {
            lock (saveLock)
            {
                var f = Path.Combine(DataDir, "state.json"); var t = f + ".tmp";
                File.WriteAllText(t, Json().Serialize(State), new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(t, f, null); else File.Move(t, f);
            }
        }
        public static RepoDef Repo(string id) { return Catalog.repos.First(r => r.id == id); }
        public static string RepoDir(string id) { return Path.Combine(Root, id); }
        public static ProductDef Product(string id)
        {
            var p = Catalog.products.FirstOrDefault(x => x.id.Equals(id, StringComparison.OrdinalIgnoreCase) || x.name.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (p == null) throw new HubException("Неизвестный плагин: " + id);
            return p;
        }
        public static string OutBundle(ProductDef p) { return Path.Combine(OutRoot, p.Bundle); }
    }

    public static class Proc
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern int GetOEMCP();

        // Never waits for grandchildren: MSBuild helpers (mspdbsrv) may keep the pipe open after exit.
        public static int Run(string exe, IEnumerable<string> args, string cwd, Action<string> line, CancellationToken ct, bool utf8 = false)
        {
            var si = new ProcessStartInfo(exe, string.Join(" ", args.Select(Quote)))
            {
                WorkingDirectory = cwd, UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true
            };
            var enc = utf8 ? Encoding.UTF8 : Encoding.GetEncoding(GetOEMCP());
            si.StandardOutputEncoding = enc; si.StandardErrorEncoding = enc;
            si.EnvironmentVariables["GIT_TERMINAL_PROMPT"] = "0";
            si.EnvironmentVariables["MSBUILDDISABLENODEREUSE"] = "1";
            si.EnvironmentVariables["VSLANG"] = "1033";
            foreach (var key in new[] { "HPEQ_JUCE_DIR", "HPEQ_HPDG_SOURCE_DIR" }) si.EnvironmentVariables.Remove(key);
            using (var p = new Process { StartInfo = si })
            {
                var eof = new CountdownEvent(2); var gate = new object();
                DataReceivedEventHandler h = (s, e) =>
                {
                    if (e.Data == null) { try { eof.Signal(); } catch { } }
                    else lock (gate) line(e.Data);
                };
                p.OutputDataReceived += h; p.ErrorDataReceived += h;
                p.Start(); p.StandardInput.Close(); p.BeginOutputReadLine(); p.BeginErrorReadLine();
                while (!p.WaitForExit(100))
                    if (ct.IsCancellationRequested)
                    {
                        try
                        {
                            var k = Process.Start(new ProcessStartInfo("taskkill", "/T /F /PID " + p.Id) { UseShellExecute = false, CreateNoWindow = true });
                            k.WaitForExit(5000);
                        }
                        catch { }
                        throw new OperationCanceledException();
                    }
                eof.Wait(3000);
                return p.ExitCode;
            }
        }
        public static string Quote(string a)
        {
            if (a.Length > 0 && a.IndexOfAny(new[] { ' ', '\t', '"' }) < 0) return a;
            var sb = new StringBuilder("\""); int bs = 0;
            foreach (var c in a)
            {
                if (c == '\\') { bs++; continue; }
                sb.Append('\\', c == '"' ? bs * 2 + 1 : bs); bs = 0; sb.Append(c);
            }
            return sb.Append('\\', bs * 2).Append('"').ToString();
        }
    }

    public static class Tools
    {
        static string cmake, git; static bool scanned;
        static readonly object gate = new object();
        static string vs = "", python = "";
        public static string CMake { get { Scan(); return cmake; } }
        public static string GitExe { get { Scan(); return git; } }
        public static string VsPath { get { Scan(); return vs; } }
        static string OnPath(string n)
        {
            foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
                try
                {
                    if (d.Trim() == "" || d.Contains("WindowsApps")) continue;
                    var f = Path.Combine(d.Trim().Trim('"'), n); if (File.Exists(f)) return f;
                }
                catch { }
            return null;
        }
        static void Scan()
        {
            lock (gate)
            {
                if (scanned) return;
                var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files";
                git = OnPath("git.exe");
                if (git == null && File.Exists(pf + @"\Git\cmd\git.exe")) git = pf + @"\Git\cmd\git.exe";
                var vw = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) + @"\Microsoft Visual Studio\Installer\vswhere.exe";
                if (File.Exists(vw))
                    try
                    {
                        Proc.Run(vw, new[] { "-latest", "-products", "*", "-requires", "Microsoft.VisualStudio.Component.VC.Tools.x86.x64", "-property", "installationPath" },
                            Path.GetTempPath(), l => { if (vs == "" && l.Contains(":")) vs = l.Trim(); }, CancellationToken.None);
                    }
                    catch { }
                cmake = OnPath("cmake.exe");
                if (cmake == null && File.Exists(pf + @"\CMake\bin\cmake.exe")) cmake = pf + @"\CMake\bin\cmake.exe";
                if (cmake == null && vs != "")
                {
                    var c = vs + @"\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe";
                    if (File.Exists(c)) cmake = c;
                }
                python = OnPath("python.exe") ?? OnPath("py.exe") ?? "";
                scanned = true;
            }
        }
        public static void Rescan() { lock (gate) { scanned = false; vs = ""; } }
        public static List<string> Missing()
        {
            Scan(); var m = new List<string>();
            if (git == null) m.Add("Git");
            if (cmake == null) m.Add("CMake");
            if (vs == "") m.Add("Visual Studio с C++");
            if (python == "") m.Add("Python 3");
            return m;
        }
    }

    public static class Git
    {
        public static int Run(string dir, Action<string> line, CancellationToken ct, params string[] args)
        {
            if (Tools.GitExe == null) throw new HubException("Git не найден. Установите Git for Windows.");
            return Proc.Run(Tools.GitExe, new[] { "-c", "core.quotepath=false" }.Concat(args), dir, line, ct, true);
        }
        public static string Out(string dir, params string[] args)
        {
            var sb = new StringBuilder();
            var rc = Run(dir, l => sb.Append(l).Append('\n'), CancellationToken.None, args);
            return rc == 0 ? sb.ToString().TrimEnd('\n') : null;
        }
        public static bool IsRepo(string dir) { return Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")); }

        public static RepoStatus Status(RepoDef r)
        {
            var s = new RepoStatus(); var d = Env.RepoDir(r.id);
            if (!IsRepo(d)) return s;
            s.exists = true;
            if (Tools.GitExe == null) { s.error = "Git не найден"; return s; }
            s.branch = Out(d, "rev-parse", "--abbrev-ref", "HEAD") ?? "?";
            var l = (Out(d, "log", "-1", "--format=%h%x09%cd%x09%s", "--date=format:%d.%m.%Y %H:%M") ?? "").Split(new[] { '\t' }, 3);
            if (l.Length == 3) { s.commit = l[0]; s.when = l[1]; s.subject = l[2]; }
            s.dirty = (Out(d, "status", "--porcelain", "-uno") ?? "").Split('\n').Count(x => x != "");
            var ab = Out(d, "rev-list", "--left-right", "--count", "HEAD...@{u}");
            if (ab == null) s.error = "ветка не связана с GitHub";
            else { var n = ab.Split('\t', ' '); s.ahead = int.Parse(n[0]); s.behind = int.Parse(n[1]); }
            return s;
        }

        // Committed tree ids of the paths that make the binary + contents of uncommitted edits in them.
        public static string Fingerprint(ProductDef p, out bool dirty)
        {
            var d = Env.RepoDir(p.repo); var sb = new StringBuilder(string.Join(";", p.defines) + p.target);
            foreach (var x in p.paths) sb.Append('|').Append(Out(d, "rev-parse", "-q", "--verify", "HEAD:" + x) ?? "none");
            var st = Out(d, new[] { "status", "--porcelain", "--no-renames", "-uall", "--" }.Concat(p.paths).ToArray()) ?? "";
            dirty = false;
            foreach (var l in st.Split('\n').Where(x => x.Length > 3))
            {
                dirty = true; sb.Append('|').Append(l);
                var f = Path.Combine(d, l.Substring(3).Trim('"'));
                try { if (File.Exists(f)) sb.Append(new FileInfo(f).Length > 20000000 ? File.GetLastWriteTimeUtc(f).Ticks.ToString() : Files.Sha(f)); }
                catch { sb.Append("busy"); }
            }
            using (var h = SHA256.Create())
                return BitConverter.ToString(h.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "").Substring(0, 24);
        }
    }

    public static class Files
    {
        public static string Sha(string f)
        {
            using (var h = SHA256.Create())
            using (var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                return BitConverter.ToString(h.ComputeHash(s)).Replace("-", "");
        }
        static readonly Dictionary<string, string> cache = new Dictionary<string, string>();
        public static string CachedSha(string f)
        {
            var i = new FileInfo(f); var k = f.ToLowerInvariant() + "|" + i.Length + "|" + i.LastWriteTimeUtc.Ticks; string v;
            lock (cache) if (cache.TryGetValue(k, out v)) return v;
            v = Sha(f); lock (cache) cache[k] = v; return v;
        }
        // A VST3 is a bundle folder, or (old style) a single file.
        public static string Binary(string bundle)
        {
            if (File.Exists(bundle)) return bundle;
            var f = Path.Combine(bundle, "Contents", "x86_64-win", Path.GetFileName(bundle));
            return File.Exists(f) ? f : null;
        }
        public static string BundleVersion(string bundle)
        {
            var b = Binary(bundle); if (b == null) return "";
            try
            {
                var m = Path.Combine(bundle, "Contents", "Resources", "moduleinfo.json");
                if (File.Exists(m)) { var x = Regex.Match(File.ReadAllText(m), "\"Version\"\\s*:\\s*\"([^\"]+)\""); if (x.Success) return x.Groups[1].Value; }
                return FileVersionInfo.GetVersionInfo(b).FileVersion ?? "";
            }
            catch { return ""; }
        }
        public static bool IsLink(string p) { return (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0; }
        public static bool Exists(string p) { return File.Exists(p) || Directory.Exists(p); }
        public static void Copy(string a, string b)
        {
            if (File.Exists(a)) { Directory.CreateDirectory(Path.GetDirectoryName(b)); File.Copy(a, b, false); return; }
            Directory.CreateDirectory(b);
            foreach (var f in Directory.GetFiles(a)) File.Copy(f, Path.Combine(b, Path.GetFileName(f)), false);
            foreach (var d in Directory.GetDirectories(a))
            {
                if (IsLink(d)) throw new HubException("Ссылка внутри бандла: " + d);
                Copy(d, Path.Combine(b, Path.GetFileName(d)));
            }
        }
        public static void Move(string a, string b) { if (Directory.Exists(a)) Directory.Move(a, b); else File.Move(a, b); }
        public static void Delete(string p)
        {
            if (File.Exists(p)) { File.SetAttributes(p, FileAttributes.Normal); File.Delete(p); }
            else if (Directory.Exists(p))
            {
                if (IsLink(p)) throw new HubException("Это ссылка, не удаляю: " + p);
                foreach (var f in Directory.GetFiles(p, "*", SearchOption.AllDirectories))
                {
                    var a = File.GetAttributes(f);
                    if ((a & FileAttributes.ReadOnly) != 0) File.SetAttributes(f, a & ~FileAttributes.ReadOnly);
                }
                Directory.Delete(p, true);
            }
        }
        public static void Verify(string a, string b)
        {
            if (File.Exists(a)) { if (Sha(a) != Sha(b)) throw new HubException("Копия отличается: " + b); return; }
            foreach (var f in Directory.GetFiles(a, "*", SearchOption.AllDirectories))
            {
                var g = b + f.Substring(a.Length);
                if (!File.Exists(g) || new FileInfo(f).Length != new FileInfo(g).Length) throw new HubException("Неполная копия: " + g);
                if (f.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase) && Sha(f) != Sha(g)) throw new HubException("Копия отличается: " + g);
            }
        }
    }
}
