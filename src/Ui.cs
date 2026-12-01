using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace HamloHub
{
    public class Ui : Window
    {
        const string Xaml = @"
<Grid xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' Background='#131416' TextElement.Foreground='#E8E6E1' TextElement.FontFamily='Segoe UI' TextElement.FontSize='13'>
 <Grid.Resources>
  <Style TargetType='Button'>
   <Setter Property='Background' Value='#2A2C30'/><Setter Property='Foreground' Value='#E8E6E1'/><Setter Property='Padding' Value='13,6'/><Setter Property='Margin' Value='6,0,0,0'/>
   <Setter Property='Template'><Setter.Value><ControlTemplate TargetType='Button'>
    <Border x:Name='b' Background='{TemplateBinding Background}' CornerRadius='5' Padding='{TemplateBinding Padding}' BorderThickness='1' BorderBrush='Transparent'>
     <ContentPresenter HorizontalAlignment='Center' VerticalAlignment='Center'/></Border>
    <ControlTemplate.Triggers>
     <Trigger Property='IsMouseOver' Value='True'><Setter TargetName='b' Property='Opacity' Value='0.82'/></Trigger>
     <Trigger Property='IsKeyboardFocused' Value='True'><Setter TargetName='b' Property='BorderBrush' Value='#E8E6E1'/></Trigger>
     <Trigger Property='IsEnabled' Value='False'><Setter TargetName='b' Property='Opacity' Value='0.38'/></Trigger>
    </ControlTemplate.Triggers></ControlTemplate></Setter.Value></Setter>
  </Style>
  <Style x:Key='Main' TargetType='Button' BasedOn='{StaticResource {x:Type Button}}'><Setter Property='Background' Value='#C8322B'/><Setter Property='FontWeight' Value='SemiBold'/></Style>
 </Grid.Resources>
 <Grid.RowDefinitions><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/><RowDefinition/><RowDefinition Height='Auto'/><RowDefinition Height='Auto'/></Grid.RowDefinitions>
 <Border Background='#1B1C1F' Padding='20,14'>
  <DockPanel>
   <Image x:Name='Logo' Width='38' Height='46' Margin='0,0,14,0' DockPanel.Dock='Left'/>
   <StackPanel DockPanel.Dock='Right' Orientation='Horizontal' VerticalAlignment='Center'>
    <Button x:Name='CheckBtn' Content='Проверить GitHub'/>
    <Button x:Name='EveryBtn' Content='Установить все'/>
    <Button x:Name='AllBtn' Content='Обновить всё' Style='{StaticResource Main}'/>
   </StackPanel>
   <StackPanel VerticalAlignment='Center'>
    <TextBlock Text='HamloProd VST HUB' FontSize='20' FontWeight='SemiBold'/>
    <TextBlock x:Name='Summary' Foreground='#9C9A94' Margin='0,2,0,0' TextTrimming='CharacterEllipsis'/>
   </StackPanel>
  </DockPanel>
 </Border>
 <Border Grid.Row='1' Padding='20,9' Background='#17181A'>
  <DockPanel>
   <Button x:Name='SiteBtn' DockPanel.Dock='Right' Content='Для сайта…'/>
   <Button x:Name='ZipBtn' DockPanel.Dock='Right' Content='Установить из ZIP…'/>
   <Button x:Name='DestBtn' DockPanel.Dock='Right' Content='Изменить…'/>
   <TextBlock Text='Устанавливать в:' Foreground='#9C9A94' VerticalAlignment='Center' Margin='0,0,8,0'/>
   <TextBlock x:Name='DestText' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
  </DockPanel>
 </Border>
 <ScrollViewer Grid.Row='2' VerticalScrollBarVisibility='Auto' Padding='20,4,12,12'><StackPanel x:Name='List'/></ScrollViewer>
 <Border x:Name='LogBox' Grid.Row='3' Height='170' Background='#0C0D0E' Visibility='Collapsed'>
  <TextBox x:Name='Log' Background='Transparent' Foreground='#B9B6AE' BorderThickness='0' IsReadOnly='True' FontFamily='Consolas' FontSize='12' VerticalScrollBarVisibility='Auto' HorizontalScrollBarVisibility='Auto' Padding='14,8'/>
 </Border>
 <Border Grid.Row='4' Background='#1B1C1F' Padding='20,9'>
  <DockPanel>
   <Button x:Name='LogBtn' DockPanel.Dock='Right' Content='Журнал'/>
   <Button x:Name='StopBtn' DockPanel.Dock='Right' Content='Остановить' Visibility='Collapsed'/>
   <ProgressBar x:Name='Bar' DockPanel.Dock='Left' Width='110' Height='5' IsIndeterminate='True' Visibility='Collapsed' Foreground='#C8322B' Background='#2A2C30' BorderThickness='0' Margin='0,0,12,0'/>
   <TextBlock x:Name='StatusText' VerticalAlignment='Center' TextTrimming='CharacterEllipsis'/>
  </DockPanel>
 </Border>
</Grid>";

        readonly Grid root;
        T E<T>(string n) where T : class { return root.FindName(n) as T; }
        Dictionary<string, RepoStatus> repos = new Dictionary<string, RepoStatus>();
        Dictionary<string, ProductStatus> products = new Dictionary<string, ProductStatus>();
        bool busy, refreshing; CancellationTokenSource cts; DateTime lastFetch = DateTime.MinValue; string fetchError = ""; string signature = "";
        List<string> missing = new List<string>();

        public Ui()
        {
            Title = "HamloProd VST HUB"; Width = 1080; Height = 820; MinWidth = 820; MinHeight = 520;
            WindowStartupLocation = WindowStartupLocation.CenterScreen; UseLayoutRounding = true;
            root = (Grid)XamlReader.Parse(Xaml); Content = root; Background = root.Background;
            try { E<Image>("Logo").Source = new BitmapImage(new Uri(Path.Combine(Env.HubDir, "assets", "logo.png"))); } catch { }
            try { Icon = BitmapFrame.Create(new Uri(Path.Combine(Env.HubDir, "assets", "app.ico"))); } catch { }
            E<Button>("CheckBtn").Click += (s, e) => Work("Проверяю GitHub", FetchAll);
            E<Button>("AllBtn").Click += (s, e) => UpdateAll();
            E<Button>("EveryBtn").Click += (s, e) =>
            {
                if (missing.Count > 0) { MessageBox.Show(this, "Для сборки не хватает: " + string.Join(", ", missing) + ".\n\nЗапустите setup.bat в папке хаба — он установит недостающее.", Title); return; }
                if (MessageBox.Show(this, "Скачать исходники, собрать и установить все плагины (" + Env.Catalog.products.Count + ")?\n\nПервая сборка с нуля занимает больше часа. Готовые и актуальные плагины пропускаются.", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes)
                    UpdateProducts(Env.Catalog.products.ToList(), true, true);
            };
            E<Button>("DestBtn").Click += (s, e) => DestMenu();
            E<Button>("ZipBtn").Click += (s, e) => Zip();
            E<Button>("SiteBtn").Click += (s, e) => Site();
            E<Button>("LogBtn").Click += (s, e) => ShowLog(E<Border>("LogBox").Visibility != Visibility.Visible);
            E<Button>("StopBtn").Click += (s, e) => { if (cts != null) cts.Cancel(); };
            Loaded += (s, e) => { Refresh(); Work("Проверяю GitHub", FetchAll); };
            Activated += (s, e) => Refresh();
            var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(25) };
            t.Tick += (s, e) =>
            {
                if (busy) return;
                if (DateTime.Now - lastFetch > TimeSpan.FromMinutes(10)) Work("Проверяю GitHub", FetchAll); else Refresh();
            };
            t.Start();
            Closing += (s, e) =>
            {
                if (!busy) return;
                if (MessageBox.Show(this, "Идёт работа. Остановить её и закрыть хаб?", Title, MessageBoxButton.YesNo) == MessageBoxResult.Yes) { if (cts != null) cts.Cancel(); }
                else e.Cancel = true;
            };
        }

        // ---- background work -------------------------------------------------------------
        void Log(string l)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                var box = E<TextBox>("Log");
                if (box.Text.Length > 300000) box.Text = box.Text.Substring(150000);
                box.AppendText(l + "\n"); box.ScrollToEnd();
                if (busy && l.Trim() != "") E<TextBlock>("StatusText").Text = step + "   " + l.Trim();
            }));
        }
        volatile string step = "";
        void Step(string s) { step = s; Log("=== " + s); }
        void ShowLog(bool on) { E<Border>("LogBox").Visibility = on ? Visibility.Visible : Visibility.Collapsed; }

        async void Work(string title, Action act)
        {
            if (busy) return;
            busy = true; cts = new CancellationTokenSource(); Ops.Ct = cts.Token; step = title;
            E<ProgressBar>("Bar").Visibility = E<Button>("StopBtn").Visibility = Visibility.Visible;
            E<TextBlock>("StatusText").Foreground = Brush("#E8E6E1"); E<TextBlock>("StatusText").Text = title;
            Render(); string error = null; var stopped = false;
            await Task.Run(() =>
            {
                try { act(); }
                catch (OperationCanceledException) { stopped = true; }
                catch (AggregateException e) { error = e.InnerException.Message; }
                catch (Exception e) { error = e.Message; }
            });
            busy = false; Ops.Ct = CancellationToken.None;
            E<ProgressBar>("Bar").Visibility = E<Button>("StopBtn").Visibility = Visibility.Collapsed;
            if (error != null) { Log("ОШИБКА: " + error); ShowLog(true); }
            E<TextBlock>("StatusText").Text = stopped ? "Остановлено" : error ?? (fetchError != "" ? fetchError : "Готово: " + title);
            E<TextBlock>("StatusText").Foreground = Brush(error != null ? "#FF7A6E" : "#E8E6E1");
            signature = ""; Refresh();
        }
        void FetchAll()
        {
            fetchError = ""; lastFetch = DateTime.Now;
            foreach (var r in Env.Catalog.repos)
            {
                Ops.Ct.ThrowIfCancellationRequested();
                try { Ops.Fetch(r, Log); } catch (HubException e) { fetchError = e.Message; Log(e.Message); }
            }
        }
        async void Refresh()
        {
            if (busy || refreshing) return;
            refreshing = true;
            try
            {
                var rs = new Dictionary<string, RepoStatus>(); var ps = new Dictionary<string, ProductStatus>(); List<string> miss = null;
                await Task.Run(() =>
                {
                    miss = Tools.Missing();
                    Parallel.ForEach(Env.Catalog.repos, r => { var s = Git.Status(r); lock (rs) rs[r.id] = s; });
                    Parallel.ForEach(Env.Catalog.products, new ParallelOptions { MaxDegreeOfParallelism = 6 }, p => { var s = Ops.Status(p); lock (ps) ps[p.id] = s; });
                });
                repos = rs; products = ps; missing = miss;
                var sig = Env.Dest + Env.Json().Serialize(Env.Catalog.repos.Select(r => rs[r.id])) + Env.Json().Serialize(Env.Catalog.products.Select(p => ps[p.id])) + string.Join(",", miss);
                if (sig != signature && !busy) { signature = sig; Render(); }
            }
            catch (Exception e) { E<TextBlock>("StatusText").Text = e.Message; }
            finally { refreshing = false; }
        }

        // ---- actions ---------------------------------------------------------------------
        static bool NeedsUpdate(ProductDef p, ProductStatus s, RepoStatus r) { return !s.upToDate || r.behind > 0; }

        bool DawClosed()
        {
            var d = Ops.RunningDaw();
            return d == null || MessageBox.Show(this, "Открыта программа " + d + ". Загруженный плагин заменить нельзя — лучше закрыть её.\n\nПродолжить всё равно?", Title, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;
        }
        // Pull → build what changed → install, for the given plug-ins. A failed build does not stop the others.
        void UpdateProducts(List<ProductDef> list, bool pull, bool onlyChanged)
        {
            if (!DawClosed()) return;
            Work(list.Count == 1 ? "Обновление " + list[0].name : "Обновление плагинов", () =>
            {
                var errors = new List<string>();
                if (pull) foreach (var id in list.Select(p => p.repo).Concat(list.Select(p => p.needsRepo).Where(x => !string.IsNullOrEmpty(x) && !Git.IsRepo(Env.RepoDir(x)))).Distinct().ToList())
                {
                    Step("GitHub: " + id);
                    try { Ops.Pull(Env.Repo(id), Log); lastFetch = DateTime.Now; } catch (HubException e) { errors.Add(e.Message); Log("ОШИБКА: " + e.Message); }
                }
                var ready = new List<ProductDef>(); var n = 0;
                foreach (var p in list)
                {
                    n++; Ops.Ct.ThrowIfCancellationRequested();
                    var s = Ops.Status(p);
                    if (onlyChanged && s.upToDate) continue;
                    if (!s.hasSource && !s.built) { errors.Add(p.name + ": нет исходников"); continue; }
                    try
                    {
                        if (s.sourceChanged) { Step("Сборка " + p.name + (list.Count > 1 ? " (" + n + " из " + list.Count + ")" : "")); Ops.Build(p, Log); }
                        ready.Add(p);
                    }
                    catch (HubException e) { errors.Add(e.Message); Log("ОШИБКА: " + e.Message); }
                }
                if (ready.Count > 0) { Step("Установка"); Ops.Install(ready, Log); }
                if (errors.Count > 0) throw new HubException(string.Join("   ", errors));
            });
        }
        void UpdateAll()
        {
            var list = Env.Catalog.products.Where(p => products.ContainsKey(p.id) && products[p.id].installed).ToList();
            if (list.Count == 0) { MessageBox.Show(this, "В этой папке ещё нет плагинов HamloProd. Установите нужные кнопкой в строке плагина.", Title); return; }
            UpdateProducts(list, true, true);
        }
        void Zip()
        {
            var d = new Microsoft.Win32.OpenFileDialog { Filter = "Пакет плагина (*.zip)|*.zip", InitialDirectory = Directory.Exists(Path.Combine(Env.Root, "_packages")) ? Path.Combine(Env.Root, "_packages") : Env.Root };
            if (d.ShowDialog(this) == true && DawClosed()) Work("Установка из ZIP", () => Ops.InstallZip(d.FileName, Log));
        }
        // Client installers for the site: builds what changed, one Setup .exe per plug-in, manifest.json for the uploader.
        void Site()
        {
            var list = Release.Products;
            var stale = list.Where(p => products.ContainsKey(p.id) && products[p.id].sourceChanged).Select(p => p.name).ToList();
            var dirty = list.Where(p => products.ContainsKey(p.id) && products[p.id].dirty).Select(p => p.name).ToList();
            var msg = "Собрать установщики для клиентов (" + list.Count + "): " + string.Join(", ", list.Select(p => p.name)) + ".\n\n"
                + "HPDG и HPDG 808 не входят — у них свои установщики.\n"
                + (stale.Count > 0 ? "\nСначала будут пересобраны: " + string.Join(", ", stale) + ".\n" : "")
                + (dirty.Count > 0 ? "\nЕсть незакоммиченные правки: " + string.Join(", ", dirty) + " — они попадут в релиз с пометкой «не публиковать».\n" : "")
                + "\nРезультат: папка _release\\<дата> с .exe, manifest.json и README для загрузки на сайт.";
            if (MessageBox.Show(this, msg, Title, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
            Work("Установщики для сайта", () => { var d = Release.Make(list, Log); Process.Start("explorer.exe", "\"" + d + "\""); });
        }
        void DestMenu()
        {
            var m = new ContextMenu { PlacementTarget = E<Button>("DestBtn"), Placement = PlacementMode.Bottom };
            Item(m, "Для всех пользователей — " + Env.SystemVst3, () => SetDest(null));
            Item(m, "Только для меня — " + Env.UserVst3, () => SetDest(Env.UserVst3));
            Item(m, "Другая папка…", () =>
            {
                using (var d = new System.Windows.Forms.FolderBrowserDialog { SelectedPath = Env.Dest, Description = "Папка VST3 (её должна сканировать DAW)" })
                    if (d.ShowDialog() == System.Windows.Forms.DialogResult.OK)
                    {
                        var full = Path.GetFullPath(d.SelectedPath).TrimEnd('\\');
                        var inRoot = (full + "\\").StartsWith(Env.Root + "\\", StringComparison.OrdinalIgnoreCase);
                        if (Path.GetPathRoot(full).TrimEnd('\\') == full || inRoot) MessageBox.Show(this, "Выберите отдельную папку, не корень диска и не папку хаба.", Title);
                        else SetDest(full);
                    }
            });
            m.IsOpen = true;
        }
        void SetDest(string d) { if (busy) return; Env.State.dest = d; Env.Save(); signature = ""; Refresh(); }
        static void Open(string p) { try { Process.Start(new ProcessStartInfo(p) { UseShellExecute = true }); } catch { } }
        static void Item(ContextMenu m, string t, Action a, bool on = true) { var i = new MenuItem { Header = t, IsEnabled = on }; i.Click += (s, e) => a(); m.Items.Add(i); }

        void More(ProductDef p, ProductStatus s, Button b)
        {
            var m = new ContextMenu { PlacementTarget = b, Placement = PlacementMode.Bottom };
            Item(m, "Собрать", () => Work("Сборка " + p.name, () => Ops.Build(p, Log)), s.hasSource && !busy);
            Item(m, "Собрать с нуля", () => Work("Чистая сборка " + p.name, () => Ops.Build(p, Log, true)), s.hasSource && !busy);
            Item(m, s.installed ? "Переустановить готовую сборку" : "Установить готовую сборку", () => { if (DawClosed()) Work("Установка " + p.name, () => Ops.Install(new[] { p }, Log)); }, s.built && !busy);
            Item(m, "Вернуть прежнюю версию", () => { if (DawClosed()) Work("Возврат " + p.name, () => Ops.Rollback(p, Log)); }, s.backups > 0 && !busy);
            m.Items.Add(new Separator());
            Item(m, "Упаковать в ZIP", () => Work("Упаковка " + p.name, () => { var z = Ops.Package(p); Log(z); Process.Start("explorer.exe", "/select,\"" + z + "\""); }), s.built && !busy);
            Item(m, "Журнал сборки", () => Open(Path.Combine(Env.LogRoot, p.id + ".log")), File.Exists(Path.Combine(Env.LogRoot, p.id + ".log")));
            Item(m, "Папка исходников", () => Open(Path.Combine(Env.RepoDir(p.repo), (p.source ?? "").Replace('/', '\\'))), s.hasSource);
            m.Items.Add(new Separator());
            Item(m, "Удалить плагин", () => Remove(p, Env.Dest), s.installed && !busy);
            foreach (var d in s.otherCopies) { var dd = d; Item(m, "Удалить вторую копию из " + d, () => Remove(p, dd), !busy); }
            m.IsOpen = true;
        }
        void Remove(ProductDef p, string dest)
        {
            if (MessageBox.Show(this, "Удалить " + p.name + " из\n" + dest + "?\n\nКопия сохранится, её можно вернуть через «Вернуть прежнюю версию».", Title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes && DawClosed())
                Work("Удаление " + p.name, () => Ops.Remove(p, dest, Log));
        }

        // ---- drawing ---------------------------------------------------------------------
        static SolidColorBrush Brush(string c) { return (SolidColorBrush)new BrushConverter().ConvertFromString(c); }
        static TextBlock Text(string t, double size, string color, bool bold = false)
        {
            return new TextBlock { Text = t, FontSize = size, Foreground = Brush(color), FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        }
        Button Btn(string t, Action a, bool main = false)
        {
            var b = new Button { Content = t, IsEnabled = !busy, VerticalAlignment = VerticalAlignment.Center };
            if (main) b.Style = (Style)root.FindResource("Main");
            b.Click += (s, e) => a(); return b;
        }

        void Render()
        {
            E<TextBlock>("DestText").Text = Env.Dest;
            foreach (var n in new[] { "CheckBtn", "EveryBtn", "AllBtn", "DestBtn", "ZipBtn", "SiteBtn" }) E<Button>(n).IsEnabled = !busy;
            var list = E<StackPanel>("List"); list.Children.Clear();
            if (products.Count == 0) { list.Children.Add(Text("Читаю состояние плагинов…", 14, "#9C9A94")); return; }
            var upd = Env.Catalog.products.Count(p => products[p.id].installed && NeedsUpdate(p, products[p.id], repos[p.repo]));
            var inst = products.Values.Count(s => s.installed);
            E<TextBlock>("Summary").Text = missing.Count > 0 ? "Для сборки не хватает: " + string.Join(", ", missing)
                : "Установлено " + inst + " из " + products.Count + (upd > 0 ? "  ·  требуют обновления: " + upd : inst > 0 ? "  ·  всё актуально" : "");
            foreach (var r in Env.Catalog.repos)
            {
                list.Children.Add(RepoHeader(r, repos[r.id]));
                foreach (var p in Env.Catalog.products.Where(x => x.repo == r.id)) list.Children.Add(Row(p, products[p.id], repos[r.id]));
            }
        }
        UIElement RepoHeader(RepoDef r, RepoStatus s)
        {
            var d = new DockPanel { Margin = new Thickness(0, 18, 0, 6) };
            var right = new StackPanel { Orientation = Orientation.Horizontal }; DockPanel.SetDock(right, Dock.Right); d.Children.Add(right);
            if (!s.exists) right.Children.Add(Btn("Скачать исходники", () => Work("Скачивание " + r.id, () => Ops.Pull(r, Log))));
            else
            {
                if (s.behind > 0) right.Children.Add(Btn("Скачать " + s.behind + " " + Commits(s.behind), () => Work("GitHub: " + r.id, () => Ops.Pull(r, Log))));
                right.Children.Add(Btn("Папка", () => Open(Env.RepoDir(r.id))));
            }
            right.Children.Add(Btn("GitHub", () => Open(r.url.Replace(".git", ""))));
            foreach (Button b in right.Children) b.Padding = new Thickness(10, 3, 10, 3);
            var t = new StackPanel();
            t.Children.Add(Text(r.name, 15, "#E8E6E1", true));
            string info = "Исходники не скачаны";
            if (s.exists)
            {
                info = s.commit + "  " + s.subject + "  ·  " + s.when;
                if (s.branch != r.branch) info = "ветка " + s.branch + "  ·  " + info;
                if (s.ahead > 0) info = "не отправлено на GitHub: " + s.ahead + "  ·  " + info;
                if (s.dirty > 0) info = "незакоммиченных файлов: " + s.dirty + "  ·  " + info;
                if (s.error != "") info = s.error + "  ·  " + info;
            }
            t.Children.Add(Text(info, 12, "#85837D")); d.Children.Add(t); return d;
        }
        static string Commits(int n) { return n % 10 == 1 && n % 100 != 11 ? "коммит" : n % 10 >= 2 && n % 10 <= 4 && (n % 100 < 12 || n % 100 > 14) ? "коммита" : "коммитов"; }

        UIElement Row(ProductDef p, ProductStatus s, RepoStatus r)
        {
            string st, color, act = null;
            if (!s.hasSource && s.installed) { st = "Установлен, без исходников"; color = "#85837D"; act = "Скачать и обновить"; }
            else if (!s.hasSource) { st = "Не установлен"; color = "#85837D"; act = "Скачать и установить"; }
            else if (!s.installed) { st = s.built && !s.sourceChanged ? "Собран, не установлен" : "Не установлен"; color = "#85837D"; act = s.built && !s.sourceChanged ? "Установить" : "Собрать и установить"; }
            else if (r.behind > 0) { st = "На GitHub есть новое"; color = "#E9B44C"; act = "Обновить"; }
            else if (s.sourceChanged && s.built) { st = "Исходники изменились"; color = "#E9B44C"; act = "Обновить"; }
            else if (s.sourceChanged) { st = "Собран не через хаб"; color = "#E9B44C"; act = "Обновить"; }
            else if (!s.upToDate) { st = "Новая сборка готова"; color = "#E9B44C"; act = "Установить"; }
            else { st = "Актуален"; color = "#7FB685"; }
            if (s.hasSource && s.installed && s.sourceChanged && s.dirty) st += " (не закоммичено)";
            if (s.otherCopies.Count > 0) { st += "  ·  есть вторая копия"; color = "#FF7A6E"; }

            var g = new Grid();
            foreach (var w in new[] { new GridLength(1.35, GridUnitType.Star), new GridLength(175), new GridLength(1.1, GridUnitType.Star), new GridLength(262) }) g.ColumnDefinitions.Add(new ColumnDefinition { Width = w });
            var a = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; a.Children.Add(Text(p.name, 14, "#E8E6E1", true)); a.Children.Add(Text(p.about, 12, "#85837D")); g.Children.Add(a);
            var v = new StackPanel { VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(v, 1);
            var ver = s.installed ? (s.sourceVersion != "" && s.sourceVersion != s.installedVersion && !s.upToDate ? s.installedVersion + "  →  " + s.sourceVersion : s.installedVersion) : s.sourceVersion;
            v.Children.Add(Text(ver, 13, "#E8E6E1")); if (s.installed) v.Children.Add(Text("сборка от " + s.installedDate, 12, "#85837D")); g.Children.Add(v);
            var c = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center }; Grid.SetColumn(c, 2);
            c.Children.Add(new System.Windows.Shapes.Ellipse { Width = 8, Height = 8, Fill = Brush(color), Margin = new Thickness(0, 1, 8, 0) });
            c.Children.Add(Text(st, 13, color)); g.Children.Add(c);
            var b = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right }; Grid.SetColumn(b, 3);
            if (act != null) b.Children.Add(Btn(act, () => UpdateProducts(new List<ProductDef> { p }, r.behind > 0 || !r.exists, false), s.installed));
            Button more = null; more = Btn("Ещё ▾", () => More(p, s, more)); more.IsEnabled = true; b.Children.Add(more); g.Children.Add(b);
            return new Border { Background = Brush("#1B1C1F"), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 9, 10, 9), Margin = new Thickness(0, 0, 0, 4), Child = g };
        }

        // Renders the real window content to a PNG (visual check without a screen).
        public static int Shot(string file)
        {
            var u = new Ui { Width = 1080, Height = 1240 };
            foreach (var r in Env.Catalog.repos) u.repos[r.id] = Git.Status(r);
            foreach (var p in Env.Catalog.products) u.products[p.id] = Ops.Status(p);
            u.missing = Tools.Missing(); u.Render(); u.E<TextBlock>("StatusText").Text = "Готово";
            u.Content = null; var g = u.root; g.Measure(new Size(1080, 1240)); g.Arrange(new Rect(0, 0, 1080, 1240)); g.UpdateLayout();
            var b = new RenderTargetBitmap(1080, 1240, 96, 96, PixelFormats.Pbgra32); b.Render(g);
            var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(b)); using (var f = File.Create(file)) enc.Save(f); return 0;
        }
    }
}
