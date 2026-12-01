using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace HamloHub
{
    // "Для сайта": client installers (Inno Setup) for the plug-ins the hub releases, plus manifest.json and a README
    // for whoever uploads them. Everything lands in _release\<date>; nothing is uploaded from here.
    public static class Release
    {
        public static string Root { get { return Path.Combine(Env.Root, "_release"); } }
        static string ToolDir { get { return Path.Combine(Env.Root, "_tools"); } }
        public static List<ProductDef> Products { get { return Env.Catalog.products.Where(p => !p.ownInstaller && !string.IsNullOrEmpty(p.appId)).ToList(); } }

        public class Entry
        {
            public string id, name, about, version, file, sha256, installTo, platform = "windows-x64", format = "VST3", minOs = "Windows 10",
                repo, commit, builtAt;
            public long size;
            public bool uncommitted, publish;
            public List<string> warnings = new List<string>(), recentChanges = new List<string>();
        }
        public class Manifest
        {
            public int schema = 1;
            public string created, publisher = "HamloProd", folder;
            public List<Entry> products = new List<Entry>();
            public List<Dictionary<string, string>> skipped = new List<Dictionary<string, string>>();
            public List<string> notIncluded = new List<string>();
        }

        // Builds what changed since the last build, then one installer per plug-in. One failure does not stop the rest.
        public static string Make(List<ProductDef> list, Action<string> log)
        {
            var iscc = Iscc(log); var redist = Redist(log); var juce = JuceLicense();
            var template = Path.Combine(Env.HubDir, "installer", "HamloPlugin.iss");
            if (!File.Exists(template)) throw new HubException("Нет шаблона установщика: " + template);
            var stamp = DateTime.Now.ToString("yyyy-MM-dd_HHmm");
            var dir = Path.Combine(Root, stamp);
            if (Directory.Exists(dir)) Files.Delete(dir);
            Directory.CreateDirectory(dir);
            var m = new Manifest { created = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:sszzz"), folder = stamp };
            m.notIncluded = Env.Catalog.products.Where(p => !list.Contains(p)).Select(p => p.name + (p.ownInstaller ? " (свой установщик)" : "")).ToList();
            foreach (var p in list)
            {
                Ops.Ct.ThrowIfCancellationRequested();
                try { m.products.Add(One(p, iscc, redist, juce, template, dir, log)); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    log("ОШИБКА " + p.name + ": " + e.Message);
                    m.skipped.Add(new Dictionary<string, string> { { "id", p.id }, { "name", p.name }, { "reason", e.Message } });
                }
            }
            File.WriteAllText(Path.Combine(dir, "manifest.json"), Pretty(Env.Json().Serialize(m)), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "SHA256SUMS.txt"), string.Concat(m.products.Select(e => e.sha256 + "  " + e.file + "\n")), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(dir, "README_FOR_AGENT.md"), Readme(m), new UTF8Encoding(false));
            File.WriteAllText(Path.Combine(Root, "latest.txt"), stamp + "\n", new UTF8Encoding(false));
            log("Готово: " + m.products.Count + " установщиков" + (m.skipped.Count > 0 ? ", не вышло: " + string.Join(", ", m.skipped.Select(s => s["name"])) : "") + " → " + dir);
            var held = m.products.Where(e => !e.publish).Select(e => e.name).ToList();
            if (held.Count > 0) log("ВНИМАНИЕ: собраны из незакоммиченных правок (publish=false): " + string.Join(", ", held));
            if (m.skipped.Count > 0 && m.products.Count == 0) throw new HubException("Ни один установщик не собран.");
            return dir;
        }

        static Entry One(ProductDef p, string iscc, string redist, string juce, string template, string dir, Action<string> log)
        {
            var s = Ops.Status(p);
            if (s.hasSource && s.sourceChanged) { log("=== Сборка " + p.name + " (исходники новее сборки)"); Ops.Build(p, log); s = Ops.Status(p); }
            if (!s.built) throw new HubException("нет готовой сборки и исходников");
            var r = Env.State.builds[p.id];
            var version = r.version; if (string.IsNullOrEmpty(version)) throw new HubException("не удалось узнать версию");
            var name = p.name.Replace(' ', '_') + "_VST3_Setup_" + version;
            log("=== Установщик " + p.name + " " + version);

            var docs = Path.Combine(Path.GetTempPath(), "hamlohub-docs-" + Guid.NewGuid().ToString("N"));
            var infoAfter = docs + "-finish.txt"; var finish = false;
            try
            {
                Directory.CreateDirectory(docs);
                var src = string.IsNullOrEmpty(p.docs) ? null : Path.Combine(Env.RepoDir(p.repo), p.docs.Replace('/', '\\'));
                if (src != null && Directory.Exists(src))
                    foreach (var f in Directory.GetFiles(src))
                    {
                        if (Path.GetFileName(f).Equals("INSTALL-FINISH.txt", StringComparison.OrdinalIgnoreCase)) { File.Copy(f, infoAfter); finish = true; }
                        else File.Copy(f, Path.Combine(docs, Path.GetFileName(f)));
                    }
                if (!File.Exists(Path.Combine(docs, "README.txt")))
                    File.WriteAllText(Path.Combine(docs, "README.txt"), p.name + " " + version + " - VST3, Windows x64 (HamloProd)\r\n\r\nInstalled to Common Files\\VST3\\" + p.Bundle + ".\r\nOpen your 64-bit DAW, rescan VST3 plug-ins and insert " + p.name + ".\r\n\r\nhttps://hamloprod.org\r\n", Encoding.ASCII);
                if (!File.Exists(Path.Combine(docs, "THIRD-PARTY-NOTICES.txt")))
                    File.WriteAllText(Path.Combine(docs, "THIRD-PARTY-NOTICES.txt"), p.name + " " + version + " - third-party notices\r\n\r\nJUCE: copyright its contributors; its original LICENSE.md is distributed\r\nunder Documentation/ThirdParty/JUCE. See that file for applicable terms.\r\n", Encoding.ASCII);
                if (!finish)
                    File.WriteAllText(infoAfter, p.name + " is installed.\r\n\r\n1. Open your 64-bit DAW and rescan VST3 plugins.\r\n2. Insert " + p.name + " (HamloProd) on a track.\r\n\r\nThe README is in Start menu -> HamloProd -> " + p.name + " README.\r\nIf Windows asks for a restart, do it before opening your DAW.\r\n", Encoding.ASCII);
                Directory.CreateDirectory(Path.Combine(docs, "ThirdParty", "JUCE"));
                File.Copy(juce, Path.Combine(docs, "ThirdParty", "JUCE", "LICENSE.md"));

                var args = new List<string> {
                    "/Q", "/DAppName=" + p.name, "/DAppGuid=" + p.appId, "/DBundle=" + p.Bundle,
                    "/DMyAppVersion=" + version, "/DMyFileVersion=" + FileVersion(version),
                    "/DSourceVst3Dir=" + Env.OutBundle(p), "/DDocsDir=" + docs, "/DVCRedistFile=" + redist,
                    "/DOutputDir=" + dir, "/DOutputName=" + name, "/DInfoAfter=" + infoAfter, template };
                var tail = new List<string>();
                if (Proc.Run(iscc, args, Env.HubDir, l => { tail.Add(l); log(l); }, Ops.Ct) != 0)
                    throw new HubException("Inno Setup: " + (tail.LastOrDefault(x => x.Trim() != "") ?? "ошибка"));
            }
            finally { try { Files.Delete(docs); Files.Delete(infoAfter); } catch { } }

            var exe = Path.Combine(dir, name + ".exe");
            if (!File.Exists(exe)) throw new HubException("Inno Setup не создал " + exe);
            var sha = Files.Sha(exe).ToLowerInvariant();
            File.WriteAllText(exe + ".sha256", sha + "  " + Path.GetFileName(exe) + "\n", Encoding.ASCII);
            var e = new Entry
            {
                id = p.id, name = p.name, about = p.about, version = version, file = Path.GetFileName(exe), sha256 = sha, size = new FileInfo(exe).Length,
                installTo = @"C:\Program Files\Common Files\VST3\" + p.Bundle, repo = p.repo, commit = r.commit, builtAt = IsoDate(r.date), uncommitted = r.dirty
            };
            if (r.dirty) e.warnings.Add("Собран из незакоммиченных правок: на GitHub этого кода нет.");
            try
            {
                var a = new List<string> { "log", "-5", "--format=%h %ad %s", "--date=short", "--" }; a.AddRange(p.paths);
                Git.Run(Env.RepoDir(p.repo), l => { if (l.Trim() != "") e.recentChanges.Add(l.Trim()); }, Ops.Ct, a.ToArray());
            }
            catch { }
            e.publish = !r.dirty;
            log(p.name + ": " + e.file + " (" + (e.size / 1048576.0).ToString("0.0") + " МБ)");
            return e;
        }

        static string IsoDate(string d)
        {
            DateTime t;
            return DateTime.TryParseExact(d, "dd.MM.yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out t) ? t.ToString("yyyy-MM-ddTHH:mm") : d;
        }
        static string FileVersion(string v)
        {
            var n = Regex.Match(v, @"^\d+(\.\d+){0,3}").Value.Split('.').ToList();
            while (n.Count < 4) n.Add("0");
            return string.Join(".", n);
        }

        // ---- tools: Inno Setup compiler, Microsoft VC++ runtime, JUCE licence ----------------------------
        static IEnumerable<string> RepoBuildDirs()
        {
            foreach (var r in Env.Catalog.repos)
            {
                var d = Env.RepoDir(r.id); yield return Path.Combine(d, "build");
                var pl = Path.Combine(d, "Plugins");
                if (Directory.Exists(pl)) foreach (var x in Directory.GetDirectories(pl)) yield return Path.Combine(x, "build");
            }
        }
        static string Iscc(Action<string> log)
        {
            var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            var pf = Environment.GetEnvironmentVariable("ProgramW6432") ?? @"C:\Program Files";
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var c = new List<string> { Path.Combine(ToolDir, "InnoSetup", "ISCC.exe"), pf86 + @"\Inno Setup 6\ISCC.exe", pf + @"\Inno Setup 6\ISCC.exe", local + @"\Programs\Inno Setup 6\ISCC.exe" };
            c.AddRange(RepoBuildDirs().Select(d => Path.Combine(d, "tools", "InnoSetup", "ISCC.exe")));
            var f = c.FirstOrDefault(File.Exists); if (f != null) return f;
            log("Скачиваю Inno Setup 6 (проверяю подпись)...");
            Directory.CreateDirectory(ToolDir);
            Ps(@"$s = Join-Path $env:HUB_TOOLS 'innosetup-6.7.3.exe'
Invoke-WebRequest 'https://github.com/jrsoftware/issrc/releases/download/is-6_7_3/innosetup-6.7.3.exe' -OutFile $s -UseBasicParsing
$g = Get-AuthenticodeSignature -LiteralPath $s
if ($g.Status -ne 'Valid' -or $g.SignerCertificate.Subject -notmatch 'Pyrsys') { Remove-Item $s; throw 'Invalid Inno Setup signature.' }
$p = Start-Process -FilePath $s -ArgumentList ('/PORTABLE=1 /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /CURRENTUSER /DIR=""' + (Join-Path $env:HUB_TOOLS 'InnoSetup') + '""') -WindowStyle Hidden -PassThru -Wait
Remove-Item $s
if ($p.ExitCode -ne 0) { throw ""Inno Setup extraction failed: $($p.ExitCode)"" }", log);
            f = Path.Combine(ToolDir, "InnoSetup", "ISCC.exe");
            if (!File.Exists(f)) throw new HubException("Inno Setup не установился: " + f);
            return f;
        }
        static string Redist(Action<string> log)
        {
            var mine = Path.Combine(ToolDir, "vc_redist.x64.exe");
            var c = new List<string> { mine }; c.AddRange(RepoBuildDirs().Select(d => Path.Combine(d, "prerequisites", "vc_redist.x64.exe")));
            var f = c.FirstOrDefault(File.Exists);
            if (f == null)
            {
                log("Скачиваю Microsoft Visual C++ Runtime...");
                Directory.CreateDirectory(ToolDir);
                Ps("Invoke-WebRequest 'https://aka.ms/vc14/vc_redist.x64.exe' -OutFile (Join-Path $env:HUB_TOOLS 'vc_redist.x64.exe') -UseBasicParsing", log);
                f = mine;
            }
            Environment.SetEnvironmentVariable("HUB_FILE", f);
            Ps(@"$g = Get-AuthenticodeSignature -LiteralPath $env:HUB_FILE
if ($g.Status -ne 'Valid' -or $g.SignerCertificate.Subject -notmatch 'Microsoft Corporation') { throw 'vc_redist.x64.exe: no valid Microsoft signature.' }", log);
            return f;
        }
        static string JuceLicense()
        {
            var f = new[] { Path.Combine(Env.BuildRoot, "rack", "_deps", "juce-src", "LICENSE.md"), Path.Combine(Env.RepoDir("HPDG808"), "JUCE", "LICENSE.md"), Path.Combine(Env.RepoDir("HPDG"), "JUCE", "LICENSE.md") }
                .FirstOrDefault(File.Exists);
            if (f == null) throw new HubException("Не найден LICENSE.md JUCE (соберите HamloRack один раз).");
            return f;
        }
        static void Ps(string script, Action<string> log)
        {
            Environment.SetEnvironmentVariable("HUB_TOOLS", ToolDir);
            var tail = new List<string>();
            var rc = Proc.Run("powershell.exe", new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-Command", "$ErrorActionPreference='Stop'; $ProgressPreference='SilentlyContinue'; " + script },
                Env.Root, l => { tail.Add(l); log(l); }, Ops.Ct);
            if (rc != 0) throw new HubException(tail.LastOrDefault(x => x.Trim() != "") ?? "PowerShell завершился с ошибкой");
        }

        // ---- output for the uploader ---------------------------------------------------------------------
        static string Readme(Manifest m)
        {
            var sb = new StringBuilder();
            sb.AppendLine("# Релиз HamloProd VST для сайта — " + m.folder);
            sb.AppendLine();
            sb.AppendLine("Папку подготовил HamloProd VST HUB. Здесь установщики плагинов для клиентов (Windows 10/11 x64, VST3).");
            sb.AppendLine("Каждый `.exe` ставит один плагин в `C:\\Program Files\\Common Files\\VST3\\` и сам доставляет Microsoft VC++ Runtime.");
            sb.AppendLine();
            sb.AppendLine("## Что делать с этой папкой");
            sb.AppendLine();
            sb.AppendLine("1. Прочитать `manifest.json` — в нём всё про каждый плагин (схема ниже).");
            sb.AppendLine("2. Публиковать только записи с `\"publish\": true`. `publish: false` — сборка из незакоммиченного кода, спросить владельца.");
            sb.AppendLine("3. Перед загрузкой сверить SHA-256 файла с `sha256` в манифесте (или `SHA256SUMS.txt`); после загрузки — сверить ещё раз на сервере.");
            sb.AppendLine("4. Имя файла содержит версию, старые версии на сервере не перезаписываются — новая версия это новый файл.");
            sb.AppendLine("5. На странице плагина показать `version`, размер, дату и ссылку на `.exe`; `sha256` можно показать для проверки.");
            sb.AppendLine("6. Установщики не подписаны цифровой подписью: Windows SmartScreen покажет «неизвестный издатель». Это ожидаемо.");
            sb.AppendLine();
            sb.AppendLine("HPDG и HPDG 808 сюда не входят: у них свои установщики, их выпускает владелец.");
            sb.AppendLine();
            sb.AppendLine("## Плагины в этом релизе");
            sb.AppendLine();
            sb.AppendLine("| Плагин | Версия | Файл | МБ | Публиковать |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var e in m.products) sb.AppendLine("| " + e.name + " | " + e.version + " | `" + e.file + "` | " + (e.size / 1048576.0).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + " | " + (e.publish ? "да" : "**нет** — " + string.Join(" ", e.warnings)) + " |");
            if (m.skipped.Count > 0)
            {
                sb.AppendLine(); sb.AppendLine("Не собраны: ");
                foreach (var s in m.skipped) sb.AppendLine("- " + s["name"] + ": " + s["reason"]);
            }
            sb.AppendLine();
            sb.AppendLine("## manifest.json");
            sb.AppendLine();
            sb.AppendLine("- `schema` — версия формата (1). `created` — когда собрано. `folder` — имя этой папки.");
            sb.AppendLine("- `products[]`: `id` (постоянный ключ плагина), `name`, `about` (описание по-русски), `version`, `file`, `size` (байты), `sha256`,");
            sb.AppendLine("  `installTo`, `platform` (`windows-x64`), `format` (`VST3`), `minOs`, `repo`, `commit`, `builtAt`, `uncommitted`, `publish`, `warnings[]`,");
            sb.AppendLine("  `recentChanges[]` (последние коммиты по этому плагину: `хеш дата текст`, текст — внутренний, на сайт без правки не выкладывать).");
            sb.AppendLine("- `skipped[]` — что не удалось собрать и почему. `notIncluded[]` — плагины, которых нет в этом релизе.");
            return sb.ToString();
        }
        static string Pretty(string json)
        {
            var sb = new StringBuilder(); int ind = 0; bool q = false, esc = false;
            for (int i = 0; i < json.Length; i++)
            {
                var c = json[i];
                if (q) { sb.Append(c); if (esc) esc = false; else if (c == '\\') esc = true; else if (c == '"') q = false; continue; }
                if (c == '"') { q = true; sb.Append(c); }
                else if ((c == '{' || c == '[') && i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(c).Append(json[i + 1]); i++; }
                else if (c == '{' || c == '[') sb.Append(c).Append('\n').Append(' ', (++ind) * 2);
                else if (c == '}' || c == ']') sb.Append('\n').Append(' ', (--ind) * 2).Append(c);
                else if (c == ',') sb.Append(c).Append('\n').Append(' ', ind * 2);
                else if (c == ':') sb.Append(": ");
                else sb.Append(c);
            }
            return sb.ToString() + "\n";
        }
    }
}
