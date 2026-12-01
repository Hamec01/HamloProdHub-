using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows;

namespace HamloHub
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] a)
        {
            try
            {
                if (a.Length == 2 && a[0] == "--job") return Installer.RunElevated(a[1]);
                Env.Load();
                if (a.Length > 0 && a[0] == "--cli") return Cli(a.Skip(1).ToArray());
                if (a.Length > 0 && a[0] == "--shot") return Ui.Shot(a[1]);
                bool first;
                using (var m = new System.Threading.Mutex(true, "HamloProdVstHub", out first))
                {
                    if (!first) { MessageBox.Show("HamloProd VST HUB уже открыт.", "HamloProd VST HUB"); return 0; }
                    return new Application().Run(new Ui());
                }
            }
            catch (Exception e)
            {
                if (a.Length > 0) { try { Console.Error.WriteLine(e.Message); } catch { } }
                else MessageBox.Show(e.Message, "HamloProd VST HUB", MessageBoxButton.OK, MessageBoxImage.Error);
                return 1;
            }
        }

        // HamloHub.exe --cli status | fetch | pull [repo] | build <id|all> | install <id> | remove <id> | rollback <id> | package <id> | zip <file> | release [id|all]
        // Option: --dest <folder> (this run only).
        static int Cli(string[] a)
        {
            var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
            var gate = new object(); Action<string> log = l => { lock (gate) w.WriteLine(l); };
            var args = a.ToList(); var i = args.IndexOf("--dest"); var saved = Env.State.dest;
            if (i >= 0) { Env.State.dest = Path.GetFullPath(args[i + 1]); args.RemoveRange(i, 2); }
            try
            {
                var cmd = args[0]; var id = args.Count > 1 ? args[1] : "all";
                var ps = cmd == "zip" || cmd == "pull" ? null : id == "all" ? Env.Catalog.products : new[] { Env.Product(id) }.ToList();
                switch (cmd)
                {
                    case "status":
                        foreach (var r in Env.Catalog.repos) { var s = Git.Status(r); log(r.id + ": " + s.branch + " " + s.commit + " behind=" + s.behind + " ahead=" + s.ahead + " dirty=" + s.dirty + " " + s.error); }
                        foreach (var p in ps) { var s = Ops.Status(p); log(p.id + ": src=" + s.sourceVersion + " built=" + (s.built ? s.builtVersion : "-") + " installed=" + (s.installed ? s.installedVersion : "-") + " changed=" + s.sourceChanged + " current=" + s.upToDate + " backups=" + s.backups); }
                        log("missing tools: " + string.Join(", ", Tools.Missing()));
                        break;
                    case "fetch": foreach (var r in Env.Catalog.repos) Ops.Fetch(r, log); break;
                    case "pull": foreach (var r in Env.Catalog.repos.Where(x => id == "all" || x.id == id)) Ops.Pull(r, log); break;
                    case "build":
                        var fail = 0;
                        foreach (var p in ps) try { var old = Env.State.dest; Env.State.dest = saved; Ops.Build(p, log); Env.State.dest = old; } catch (HubException e) { fail++; log("FAIL " + p.id + ": " + e.Message); }
                        return fail == 0 ? 0 : 1;
                    case "install": Ops.Install(ps, log); break;
                    case "remove": foreach (var p in ps) Ops.Remove(p, Env.Dest, log); break;
                    case "rollback": foreach (var p in ps) Ops.Rollback(p, log); break;
                    case "package": foreach (var p in ps) log(Ops.Package(p)); break;
                    case "zip": Ops.InstallZip(id, log); break;
                    case "release": log(Release.Make(id == "all" ? Release.Products : ps, log)); break;
                    default: log("Неизвестная команда"); return 2;
                }
                return 0;
            }
            catch (HubException e) { log("ОШИБКА: " + e.Message); return 1; }
        }
    }
}
