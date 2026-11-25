using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace HamloHub
{
    public class Job
    {
        public string action, source, dest, bundle, backup;   // action: install | remove
        public List<string> retire = new List<string>();      // older names of the same plug-in
    }

    public static class Installer
    {
        public static bool IsAdmin() { return new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator); }
        static bool Writable(string dir)
        {
            try
            {
                var d = dir; while (!Directory.Exists(d)) { d = Path.GetDirectoryName(d); if (d == null) return false; }
                var t = Path.Combine(d, ".hub-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(t); Directory.Delete(t); return true;
            }
            catch { return false; }
        }
        static void Check(string bundle)
        {
            if (string.IsNullOrEmpty(bundle) || Path.GetFileName(bundle) != bundle || !bundle.EndsWith(".vst3", StringComparison.OrdinalIgnoreCase))
                throw new HubException("Недопустимое имя бандла: " + bundle);
        }

        // Runs here when the folder is writable, otherwise once through the Windows administrator prompt.
        public static void Run(List<Job> jobs, Action<string> log)
        {
            if (jobs.Count == 0) return;
            if (IsAdmin() || jobs.All(j => Writable(j.dest))) { ApplyAll(jobs, log); return; }
            var file = Path.Combine(Path.GetTempPath(), "hamlohub-" + Guid.NewGuid().ToString("N") + ".json");
            File.WriteAllText(file, Env.Json().Serialize(jobs), new UTF8Encoding(false));
            try
            {
                log("Нужны права администратора: подтвердите запрос Windows.");
                Process p;
                try
                {
                    p = Process.Start(new ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location, "--job \"" + file + "\"")
                    { Verb = "runas", UseShellExecute = true, WindowStyle = ProcessWindowStyle.Hidden });
                }
                catch (System.ComponentModel.Win32Exception) { throw new HubException("Запрос администратора отклонён — ничего не изменено."); }
                p.WaitForExit();
                var text = File.Exists(file + ".log") ? File.ReadAllText(file + ".log", Encoding.UTF8) : "";
                var lines = text.Split('\n').Select(x => x.TrimEnd()).Where(x => x != "").ToList();
                foreach (var l in lines) log(l);
                if (p.ExitCode != 0) throw new HubException(lines.LastOrDefault() ?? "Установка не выполнена.");
            }
            finally { foreach (var f in new[] { file, file + ".log" }) try { File.Delete(f); } catch { } }
        }
        public static int RunElevated(string file)
        {
            var sb = new StringBuilder(); var rc = 0;
            try { ApplyAll(Env.Json().Deserialize<List<Job>>(File.ReadAllText(file, Encoding.UTF8)), l => sb.AppendLine(l)); }
            catch (Exception e) { sb.AppendLine(e.Message); rc = 1; }
            File.WriteAllText(file + ".log", sb.ToString(), Encoding.UTF8); return rc;
        }

        // One busy plug-in does not stop the others.
        static void ApplyAll(List<Job> jobs, Action<string> log)
        {
            var errors = new List<string>();
            foreach (var j in jobs) try { Apply(j, log); } catch (Exception e) { errors.Add(e.Message); }
            if (errors.Count > 0) throw new HubException(string.Join("   ", errors));
        }
        static string Explain(Exception e, string target)
        {
            if (e is IOException || e is UnauthorizedAccessException)
                return "Плагин занят (закройте DAW) или нет доступа: " + target + " — " + e.Message;
            return e.Message;
        }

        // Stage a full copy, swap by rename, restore the previous bundles on any failure.
        public static void Apply(Job j, Action<string> log)
        {
            Check(j.bundle); foreach (var r in j.retire) Check(r);
            var target = Path.Combine(j.dest, j.bundle);
            var install = j.action == "install";
            if (!install && j.action != "remove") throw new HubException("Неизвестное действие");
            if (install && Files.Binary(j.source) == null) throw new HubException("Нет готовой сборки: " + j.source);
            Directory.CreateDirectory(j.dest);
            if (Files.IsLink(j.dest)) throw new HubException("Папка установки — ссылка: " + j.dest);
            var parent = Path.GetDirectoryName(j.dest.TrimEnd('\\'));
            var stage = Path.Combine(parent != null && Writable(parent) ? parent : j.dest, ".hamlohub-" + Guid.NewGuid().ToString("N"));
            var moved = new List<string[]>(); var keep = false; var placed = false;
            try
            {
                Directory.CreateDirectory(Path.Combine(stage, "old"));
                var fresh = Path.Combine(stage, "new", j.bundle);
                if (install) { Files.Copy(j.source, fresh); Files.Verify(j.source, fresh); }
                foreach (var name in new[] { j.bundle }.Concat(j.retire))
                {
                    var t = Path.Combine(j.dest, name); if (!Files.Exists(t)) continue;
                    if (Files.IsLink(t)) throw new HubException("Это ссылка, не трогаю: " + t);
                    var o = Path.Combine(stage, "old", name);
                    Files.Move(t, o); moved.Add(new[] { o, t });
                }
                if (!install && moved.Count == 0) { log(j.bundle + ": уже удалён"); return; }
                if (install) { Files.Move(fresh, target); placed = true; }
                // The backup must be complete before the old bundle is dropped.
                var made = new List<string>();
                try
                {
                    foreach (var m in moved)
                    {
                        var b = Path.Combine(j.backup, Path.GetFileName(m[0])); made.Add(b);
                        Files.Copy(m[0], b); Files.Verify(m[0], b);
                    }
                }
                catch { foreach (var b in made) try { Files.Delete(b); } catch { } throw; }
                log(install ? "Установлен: " + target : "Удалён: " + target);
                foreach (var m in moved.Where(x => !x[1].Equals(target, StringComparison.OrdinalIgnoreCase))) log("Убран старый вариант: " + m[1]);
            }
            catch (Exception e)
            {
                try
                {
                    if (placed) Files.Move(target, Path.Combine(stage, "failed.vst3"));
                    foreach (var m in Enumerable.Reverse(moved)) Files.Move(m[0], m[1]);
                }
                catch { keep = true; throw new HubException("Не удалось вернуть прежнюю версию, она сохранена здесь: " + stage); }
                throw new HubException(Explain(e, target));
            }
            finally { if (!keep) try { Files.Delete(stage); } catch { log("Осталась временная папка: " + stage); } }
        }
    }

    public static class Ops
    {
        public static CancellationToken Ct = CancellationToken.None;
        static readonly string[] daws = { "FL64", "FL", "FL64 (scaled)", "reaper", "Cubase", "Studio One", "Bitwig Studio", "Ableton" };
        public static string RunningDaw()
        {
            foreach (var p in Process.GetProcesses())
                try { if (daws.Any(d => p.ProcessName.Equals(d, StringComparison.OrdinalIgnoreCase) || (d.Length > 4 && p.ProcessName.StartsWith(d, StringComparison.OrdinalIgnoreCase)))) return p.ProcessName; }
                catch { }
            return null;
        }

        public static void Fetch(RepoDef r, Action<string> log)
        {
            var d = Env.RepoDir(r.id); if (!Git.IsRepo(d)) return;
            var last = "";
            if (Git.Run(d, l => last = l, Ct, "fetch", "--prune", "origin") != 0) throw new HubException(r.id + ": GitHub недоступен — " + last);
        }
        public static void Pull(RepoDef r, Action<string> log)
        {
            var d = Env.RepoDir(r.id);
            if (!Git.IsRepo(d))
            {
                if (Directory.Exists(d) && Directory.EnumerateFileSystemEntries(d).Any()) throw new HubException("Папка занята и это не git: " + d);
                log("Скачиваю " + r.url);
                if (Git.Run(Env.Root, log, Ct, "clone", "-c", "core.longpaths=true", "--branch", r.branch, r.url, d) != 0) throw new HubException(r.id + ": не удалось скачать (нет доступа?)");
                return;
            }
            Fetch(r, log); var s = Git.Status(r);
            if (s.branch != r.branch) log("ВНИМАНИЕ: " + r.id + " стоит на ветке " + s.branch + ", а не " + r.branch);
            if (s.error != "") { log(r.id + ": " + s.error + ", пул пропущен"); return; }
            if (s.behind == 0) { log(r.id + ": новых коммитов нет"); return; }
            if (s.ahead > 0) throw new HubException(r.id + ": локальные и GitHub-коммиты разошлись (" + s.ahead + " / " + s.behind + "), нужно слить вручную.");
            if (Git.Run(d, log, Ct, "merge", "--ff-only", "@{u}") != 0)
                throw new HubException(r.id + ": обновлению мешают незакоммиченные правки. Ничего не изменено.");
        }

        public static string SourceVersion(ProductDef p)
        {
            try
            {
                var t = File.ReadAllText(Path.Combine(Env.RepoDir(p.repo), p.versionFile), Encoding.UTF8);
                var v = Regex.Match(t, p.versionRegex).Groups[1].Value;
                if (!string.IsNullOrEmpty(p.versionLabelRegex)) { var m = Regex.Match(t, p.versionLabelRegex); if (m.Success) v += "-" + m.Groups[1].Value; }
                return v;
            }
            catch { return ""; }
        }
        static string Expand(string s) { return s.Replace("{root}", Env.Root.Replace('\\', '/')).Replace("{build}", Env.BuildRoot.Replace('\\', '/')); }

        public static void Configure(ProductDef p, Action<string> log)
        {
            if (Tools.CMake == null) throw new HubException("CMake не найден.");
            if (Tools.VsPath == "") throw new HubException("Не найдена Visual Studio с компонентом C++.");
            if (!Git.IsRepo(Env.RepoDir(p.repo))) throw new HubException("Исходники не скачаны: " + p.repo);
            if (!string.IsNullOrEmpty(p.needsRepo) && !Directory.Exists(Env.RepoDir(p.needsRepo)))
                throw new HubException(p.name + " использует JUCE из " + p.needsRepo + " — сначала скачайте его.");
            if (!string.IsNullOrEmpty(p.needsConfigured) && !File.Exists(Path.Combine(Env.BuildRoot, p.needsConfigured, "_deps", "juce-src", "CMakeLists.txt")))
            { log("Готовлю общий JUCE..."); Configure(Env.Product(p.needsConfigured), log); }
            var src = Path.GetFullPath(Path.Combine(Env.RepoDir(p.repo), p.source ?? "")).TrimEnd('\\');
            var b = Path.Combine(Env.BuildRoot, p.build);
            var cache = Path.Combine(b, "CMakeCache.txt");
            if (File.Exists(cache))
            {
                var m = Regex.Match(File.ReadAllText(cache), @"(?m)^CMAKE_HOME_DIRECTORY:INTERNAL=(.*?)\r?$");
                if (!m.Success || !string.Equals(Path.GetFullPath(m.Groups[1].Value.Trim()).TrimEnd('\\'), src, StringComparison.OrdinalIgnoreCase))
                { log("Папка сборки от другого места — начинаю с чистой."); Files.Delete(b); }
            }
            var a = new List<string> { "-S", src, "-B", b };
            if (!File.Exists(cache)) { a.Add("-A"); a.Add("x64"); }
            a.AddRange(p.defines.Select(d => "-D" + Expand(d)));
            if (Proc.Run(Tools.CMake, a, Env.Root, log, Ct) != 0) throw new HubException(p.name + ": ошибка настройки CMake (см. лог).");
        }
        static void Compile(string dir, string target, Action<string> log)
        {
            if (Proc.Run(Tools.CMake, new[] { "--build", dir, "--config", "Release", "--parallel", "4", "--target", target, "--", "/p:CL_MPCount=2", "/v:m", "/nologo" }, Env.Root, log, Ct) != 0)
                throw new HubException(target + ": ошибка компиляции (см. лог).");
        }
        public static void Build(ProductDef p, Action<string> ui, bool clean = false)
        {
            using (var w = new StreamWriter(Path.Combine(Env.LogRoot, p.id + ".log"), false, new UTF8Encoding(true)) { AutoFlush = true })
            {
                var gate = new object();
                Action<string> log = l => { lock (gate) w.WriteLine(l); ui(l); };
                if (!Git.IsRepo(Env.RepoDir(p.repo))) throw new HubException("Исходники не скачаны: " + p.repo);
                bool dirty; var fp = Git.Fingerprint(p, out dirty);
                var b = Path.Combine(Env.BuildRoot, p.build);
                if (clean && Directory.Exists(b)) { log("Чистая сборка: удаляю " + b); Files.Delete(b); }
                Configure(p, log);
                var art = Path.Combine(b, p.artefact.Replace('/', '\\'));
                // Force the link step, so resources copied after linking (HPDG samples) are always fresh.
                var old = Files.Binary(art); if (old != null) File.Delete(old);
                if (!string.IsNullOrEmpty(p.preTarget)) Compile(b, p.preTarget, log);
                Compile(b, p.target, log);
                if (Files.Binary(art) == null) throw new HubException("Сборка прошла, но VST3 не найден: " + art);
                bool d2;
                if (Git.Fingerprint(p, out d2) != fp) throw new HubException(p.name + ": исходники изменились во время сборки — соберите ещё раз.");
                Directory.CreateDirectory(Env.OutRoot);
                var o = Env.OutBundle(p); var tmp = o + ".new";
                Files.Delete(tmp); Files.Copy(art, tmp); Files.Delete(o); Files.Move(tmp, o);
                Env.State.builds[p.id] = new BuildReceipt
                {
                    fingerprint = fp, dirty = dirty, commit = Git.Out(Env.RepoDir(p.repo), "rev-parse", "--short", "HEAD"),
                    sha = Files.Sha(Files.Binary(o)), version = SourceVersion(p), date = DateTime.Now.ToString("dd.MM.yyyy HH:mm")
                };
                Env.Save(); log(p.name + ": собран → " + o);
            }
        }

        static string NewBackup(ProductDef p) { return Path.Combine(Env.BackupRoot, p.id, DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")); }
        public static Job InstallJob(ProductDef p, string source = null)
        {
            return new Job { action = "install", source = source ?? Env.OutBundle(p), dest = Env.Dest, bundle = p.Bundle, backup = NewBackup(p), retire = p.replaces };
        }
        public static void Install(IEnumerable<ProductDef> ps, Action<string> log)
        {
            var list = ps.ToList();
            Installer.Run(list.Select(p => InstallJob(p)).ToList(), log); foreach (var p in list) Prune(p);
        }
        public static void Remove(ProductDef p, string dest, Action<string> log)
        {
            Installer.Run(new List<Job> { new Job { action = "remove", dest = dest, bundle = p.Bundle, backup = NewBackup(p) } }, log); Prune(p);
        }
        public static List<string> Backups(ProductDef p)
        {
            var d = Path.Combine(Env.BackupRoot, p.id);
            return Directory.Exists(d)
                ? Directory.GetDirectories(d).Where(x => Files.Binary(Path.Combine(x, p.Bundle)) != null).OrderByDescending(x => x).ToList()
                : new List<string>();
        }
        static void Prune(ProductDef p) { foreach (var x in Backups(p).Skip(3)) try { Files.Delete(x); } catch { } }
        public static void Rollback(ProductDef p, Action<string> log)
        {
            var b = Backups(p).FirstOrDefault(); if (b == null) throw new HubException(p.name + ": нет сохранённой прежней версии.");
            var j = InstallJob(p, Path.Combine(b, p.Bundle)); j.retire = new List<string>();
            Installer.Run(new List<Job> { j }, log);
            Prune(p);
        }
        public static string Package(ProductDef p)
        {
            var o = Env.OutBundle(p); if (Files.Binary(o) == null) throw new HubException("Сначала соберите " + p.name);
            var dir = Path.Combine(Env.Root, "_packages"); Directory.CreateDirectory(dir);
            BuildReceipt r; Env.State.builds.TryGetValue(p.id, out r);
            var z = Path.Combine(dir, p.name.Replace(' ', '_') + "-" + (r == null ? SourceVersion(p) : r.version) + "-win64.zip");
            if (File.Exists(z)) File.Delete(z);
            ZipFile.CreateFromDirectory(o, z, CompressionLevel.Optimal, true); return z;
        }
        // Ready-made package: only bundles known to the catalog, unpacked only inside our temp folder.
        public static void InstallZip(string zip, Action<string> log)
        {
            var tmp = Path.Combine(Path.GetFullPath(Path.GetTempPath()), "hamlohub-zip-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tmp);
                using (var z = ZipFile.OpenRead(zip))
                    foreach (var e in z.Entries)
                    {
                        var f = Path.GetFullPath(Path.Combine(tmp, e.FullName));
                        if (!f.StartsWith(tmp + "\\", StringComparison.OrdinalIgnoreCase)) throw new HubException("Небезопасный путь в архиве.");
                        if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(f); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(f)); e.ExtractToFile(f);
                    }
                var jobs = Env.Catalog.products
                    .Select(p => new { p, s = Directory.GetDirectories(tmp, p.Bundle, SearchOption.AllDirectories).FirstOrDefault(x => Files.Binary(x) != null) })
                    .Where(x => x.s != null).Select(x => InstallJob(x.p, x.s)).ToList();
                if (jobs.Count == 0) throw new HubException("В архиве нет плагинов HamloProd.");
                Installer.Run(jobs, log);
            }
            finally { try { Files.Delete(tmp); } catch { } }
        }

        public static ProductStatus Status(ProductDef p)
        {
            var s = new ProductStatus(); s.hasSource = Git.IsRepo(Env.RepoDir(p.repo)) && Tools.GitExe != null; s.sourceVersion = SourceVersion(p);
            if (s.hasSource) s.fingerprint = Git.Fingerprint(p, out s.dirty);
            BuildReceipt r; Env.State.builds.TryGetValue(p.id, out r);
            var o = Files.Binary(Env.OutBundle(p));
            s.built = r != null && o != null;
            if (s.built) { s.builtSha = Files.CachedSha(o); s.builtVersion = r.version; }
            s.sourceChanged = s.hasSource && (!s.built || r.fingerprint != s.fingerprint);
            var t = Path.Combine(Env.Dest, p.Bundle); var b = Files.Binary(t);
            if (b != null)
            {
                s.installed = true; s.installedSha = Files.CachedSha(b);
                s.installedVersion = s.built && s.installedSha == s.builtSha ? s.builtVersion : Files.BundleVersion(t);
                s.installedDate = File.GetLastWriteTime(b).ToString("dd.MM.yyyy");
            }
            s.upToDate = s.installed && s.built && !s.sourceChanged && s.installedSha == s.builtSha;
            foreach (var d in new[] { Env.SystemVst3, Env.UserVst3 })
                if (!d.Equals(Env.Dest, StringComparison.OrdinalIgnoreCase) && Files.Binary(Path.Combine(d, p.Bundle)) != null) s.otherCopies.Add(d);
            s.backups = Backups(p).Count; return s;
        }
    }
}
