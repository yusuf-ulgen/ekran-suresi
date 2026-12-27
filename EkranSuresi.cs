// Ekran Süresi v3 - hafif ekran süresi takipçisi (Windows, .NET Framework 4.x)
// Derleme (Windows'ta hazır gelen derleyiciyle): derle.bat
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: System.Reflection.AssemblyTitle("Ekran Süresi")]
[assembly: System.Reflection.AssemblyProduct("Ekran Süresi")]
[assembly: System.Reflection.AssemblyVersion("3.0.0.0")]

namespace EkranSuresi
{
    static class Native
    {
        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] public static extern int GetWindowTextLength(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool GetLastInputInfo(ref LASTINPUTINFO lii);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool EnumChildWindows(IntPtr parent, EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
        [DllImport("user32.dll")] public static extern int GetSystemMetrics(int i);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")] public static extern int GetWindowLong(IntPtr h, int idx);
        [DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(IntPtr h, int attr, out int val, int size);
        [DllImport("dwmapi.dll")] public static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int val, int size);
        [DllImport("kernel32.dll")] public static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr h);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern bool QueryFullProcessImageName(IntPtr h, int flags, StringBuilder sb, ref int size);
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern ulong GetTickCount64();

        [StructLayout(LayoutKind.Sequential)] public struct LASTINPUTINFO { public uint cbSize; public uint dwTime; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] public struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

        public static uint IdleMs()
        {
            var lii = new LASTINPUTINFO(); lii.cbSize = (uint)Marshal.SizeOf(lii);
            if (!GetLastInputInfo(ref lii)) return 0;
            return unchecked((uint)Environment.TickCount - lii.dwTime);
        }

        public static void TrimMemory()
        {
            try
            {
                GC.Collect(); GC.WaitForPendingFinalizers(); GC.Collect();
                SetProcessWorkingSetSize(GetCurrentProcess(), (IntPtr)(-1), (IntPtr)(-1));
            }
            catch { }
        }

        public static void DarkTitleBar(IntPtr h)
        {
            try { int on = 1; if (DwmSetWindowAttribute(h, 20, ref on, 4) != 0) DwmSetWindowAttribute(h, 19, ref on, 4); } catch { }
        }
    }

    // Bir günün verisi
    class DayData
    {
        public Dictionary<string, double> Apps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);  // odak (aktif pencere)
        public Dictionary<string, double> Side = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);  // diğer ekranda açık
        public Dictionary<string, double> Sites = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, double> Details = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase); // "site\u001fiçerik"
        public Dictionary<string, string> Names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> Paths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public double[] Hours = new double[24];
        public bool HasHours;
        public int Goal; // o günün hedefi (dakika), 0 = yok

        public double Total { get { return HasHours ? Hours.Sum() : Apps.Values.Sum(); } }
    }

    static class Store
    {
        public static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EkranSuresi", "veri");

        static string FileFor(DateTime d) { return Path.Combine(Dir, d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".tsv"); }
        static double Num(string s) { double v; double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v); return v; }

        public static DayData Load(DateTime d)
        {
            var data = new DayData();
            string f = FileFor(d);
            if (!File.Exists(f)) return data;
            try
            {
                foreach (var line in File.ReadAllLines(f, Encoding.UTF8))
                {
                    var p = line.Split('\t');
                    if (p.Length < 3) continue;
                    switch (p[0])
                    {
                        case "A": if (p.Length >= 4) { data.Apps[p[1]] = Num(p[3]); if (p[2].Length > 0) data.Names[p[1]] = p[2]; } break;
                        case "B": data.Side[p[1]] = Num(p[2]); break;
                        case "S": data.Sites[p[1]] = Num(p[2]); break;
                        case "G": data.Goal = (int)Num(p[2]); break;
                        case "P": data.Paths[p[1]] = p[2]; break;
                        case "D": if (p.Length >= 4) data.Details[p[1] + "\u001f" + p[2]] = Num(p[3]); break;
                        case "H": { int h; if (int.TryParse(p[1], out h) && h >= 0 && h < 24) { data.Hours[h] = Num(p[2]); data.HasHours = true; } } break;
                    }
                }
            }
            catch { }
            return data;
        }

        public static void Save(DateTime d, DayData data)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var sb = new StringBuilder();
                Func<double, string> n = v => v.ToString("0", CultureInfo.InvariantCulture);
                foreach (var kv in data.Apps)
                {
                    string nm; data.Names.TryGetValue(kv.Key, out nm);
                    sb.Append("A\t").Append(Clean(kv.Key)).Append('\t').Append(Clean(nm ?? "")).Append('\t').Append(n(kv.Value)).Append('\n');
                }
                foreach (var kv in data.Side) sb.Append("B\t").Append(Clean(kv.Key)).Append('\t').Append(n(kv.Value)).Append('\n');
                foreach (var kv in data.Sites) sb.Append("S\t").Append(Clean(kv.Key)).Append('\t').Append(n(kv.Value)).Append('\n');
                foreach (var kv in data.Details)
                {
                    int x = kv.Key.IndexOf('\u001f'); if (x < 0) continue;
                    sb.Append("D\t").Append(Clean(kv.Key.Substring(0, x))).Append('\t').Append(Clean(kv.Key.Substring(x + 1))).Append('\t').Append(n(kv.Value)).Append('\n');
                }
                foreach (var kv in data.Paths) sb.Append("P\t").Append(Clean(kv.Key)).Append('\t').Append(Clean(kv.Value)).Append('\n');
                if (data.HasHours) for (int h = 0; h < 24; h++) if (data.Hours[h] > 0) sb.Append("H\t").Append(h).Append('\t').Append(n(data.Hours[h])).Append('\n');
                if (data.Goal > 0) sb.Append("G\thedef\t").Append(n(data.Goal)).Append('\n');
                string f = FileFor(d), tmp = f + ".tmp";
                File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(false));
                if (File.Exists(f)) File.Replace(tmp, f, null); else File.Move(tmp, f);
            }
            catch { }
        }

        static string Clean(string s) { return s.Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' '); }
    }

    // Chrome eklentisinden gelen aktif sekme bilgisini dinleyen minik yerel sunucu (yalnızca 127.0.0.1)
    class TabListener
    {
        public const int Port = 47811;
        public const string Hidden = "-"; // gizli sekme / bilinmeyen pencere
        public volatile string CurrentSite, CurrentDetail;
        public volatile bool Connected;
        TcpListener listener;

        public void Start()
        {
            try
            {
                listener = new TcpListener(IPAddress.Loopback, Port);
                listener.Start();
                listener.BeginAcceptTcpClient(OnAccept, null);
            }
            catch { listener = null; }
        }

        void OnAccept(IAsyncResult ar)
        {
            TcpClient c = null;
            try { c = listener.EndAcceptTcpClient(ar); } catch { }
            try { listener.BeginAcceptTcpClient(OnAccept, null); } catch { }
            if (c == null) return;
            try
            {
                using (c)
                {
                    c.ReceiveTimeout = 2000; c.SendTimeout = 2000;
                    var s = c.GetStream();
                    var buf = new byte[4096];
                    int n = s.Read(buf, 0, buf.Length);
                    string req = Encoding.UTF8.GetString(buf, 0, Math.Max(0, n));
                    int sp1 = req.IndexOf(' '), sp2 = sp1 < 0 ? -1 : req.IndexOf(' ', sp1 + 1);
                    if (sp2 > sp1)
                    {
                        string path = req.Substring(sp1 + 1, sp2 - sp1 - 1);
                        int q = path.IndexOf('?');
                        if (path.StartsWith("/tab") && q >= 0)
                        {
                            string d = null, x = null;
                            foreach (var part in path.Substring(q + 1).Split('&'))
                            {
                                int eq = part.IndexOf('='); if (eq < 0) continue;
                                string v = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                                if (part.StartsWith("d=")) d = v; else if (part.StartsWith("x=")) x = v;
                            }
                            d = SiteParse.Sanitize(d ?? "").ToLowerInvariant();
                            if (d.Length > 100) d = d.Substring(0, 100);
                            x = SiteParse.Sanitize(x ?? "");
                            if (x.Length > 90) x = x.Substring(0, 90);
                            CurrentDetail = x.Length == 0 ? null : x;
                            CurrentSite = d.Length == 0 ? Hidden : d;
                            Connected = true;
                        }
                    }
                    var resp = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nAccess-Control-Allow-Origin: *\r\nContent-Type: text/plain\r\nContent-Length: 2\r\nConnection: close\r\n\r\nok");
                    s.Write(resp, 0, resp.Length);
                }
            }
            catch { }
        }

        public void Stop() { try { if (listener != null) listener.Stop(); } catch { } }
    }

    class Tracker
    {
        const uint IdleLimitMs = 5 * 60 * 1000; // 5 dk hareketsizlikte sayma
        static readonly string[] Browsers = { "chrome.exe", "msedge.exe", "brave.exe", "opera.exe", "vivaldi.exe" };
        static readonly string[] ShellClasses = { "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow" };

        public static bool IsBrowser(string exe) { return Browsers.Contains((exe ?? "").ToLowerInvariant()); }

        public DateTime Day = DateTime.Today;
        public DayData Today;
        public readonly TabListener Tabs = new TabListener();
        readonly object sync = new object();
        public object Sync { get { return sync; } }

        int lastTick = Environment.TickCount;
        readonly Dictionary<uint, string[]> pidCache = new Dictionary<uint, string[]>();
        readonly Dictionary<string, string> descCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int sinceSave;

        public Tracker()
        {
            Today = Store.Load(Day);
            // eski sürümden kalan bugünkü veride saat dağılımı yok: toplam kaybolmasın diye şu anki saate yaz
            if (!Today.HasHours && Today.Apps.Count > 0) Today.Hours[DateTime.Now.Hour] = Today.Apps.Values.Sum();
            Today.HasHours = true;
            Today.Goal = Settings.GoalMinutes;
            DateTime boot = DateTime.MinValue;
            try { boot = DateTime.Now.AddMilliseconds(-(double)Native.GetTickCount64()); } catch { }
            Vows.Load(DateTime.Now, boot);
            Tabs.Start();
        }

        public readonly Promises Vows = new Promises(Path.Combine(SafeFile.Root, "sozler.tsv"));
        public event Action<string, string, string> Notice; // (tür, başlık, metin)
        DateTime lastWall = DateTime.Now;
        double streak, streakTold; // aralıksız çalışma (sn)
        int ticks;

        public void Tick()
        {
            int now = Environment.TickCount;
            double dt = unchecked(now - lastTick) / 1000.0;
            lastTick = now;
            DateTime wall = DateTime.Now;
            if (dt > 60) Vows.Slept(lastWall); // program bu kadar durduysa bilgisayar uykudaydı
            if (dt >= IdleLimitMs / 1000) streak = streakTold = 0;
            lastWall = wall;
            Vows.Tick(wall);
            if (dt <= 0 || dt > 5) dt = 1; // uyku/bekleme sonrası sıçramaları yok say

            if (DateTime.Today != Day)
            {
                lock (sync) { Store.Save(Day, Today); Day = DateTime.Today; Today = new DayData(); Today.HasHours = true; pidCache.Clear(); }
            }
            Today.Goal = Settings.GoalMinutes;

            bool active = Native.IdleMs() < IdleLimitMs;
            if (active) Count(dt);
            CheckGoal();
            CheckBreak(active, dt);
            if (++ticks % 5 == 0) CheckLimits();
            if (active && ticks % 60 == 0) CheckWeek(wall);

            if (++sinceSave >= 60) { sinceSave = 0; Save(); }
        }

        void Count(double dt)
        {
            IntPtr fg = Native.GetForegroundWindow();
            string fgExe = null;
            IntPtr fgMon = IntPtr.Zero;
            if (fg != IntPtr.Zero)
            {
                string[] info = Proc(fg);
                if (info != null && !info[0].Equals("LockApp.exe", StringComparison.OrdinalIgnoreCase))
                {
                    fgExe = info[0];
                    fgMon = Native.MonitorFromWindow(fg, 2);
                    bool isChrome = fgExe.Equals("chrome.exe", StringComparison.OrdinalIgnoreCase);
                    // Gizli sekme: eklenti bağlıyken Chrome odakta ama eklenti "normal pencere yok" diyorsa hiçbir şey kaydetme
                    if (isChrome && Tabs.Connected && Tabs.CurrentSite == TabListener.Hidden) return;
                    lock (sync)
                    {
                        Today.Hours[DateTime.Now.Hour] += dt;
                        Add(Today.Apps, fgExe, dt);
                        Remember(info);
                        if (Browsers.Contains(fgExe.ToLowerInvariant()))
                        {
                            string site, detail;
                            if (isChrome && Tabs.Connected) { site = Tabs.CurrentSite; detail = Tabs.CurrentDetail; }
                            else SiteParse.FromWindowTitle(WindowTitle(fg), out site, out detail);
                            if (!string.IsNullOrEmpty(site) && site != TabListener.Hidden)
                            {
                                Add(Today.Sites, site, dt);
                                if (!string.IsNullOrEmpty(detail) && SiteParse.WantsDetail(site)) Add(Today.Details, site + "\u001f" + detail, dt);
                            }
                        }
                    }
                }
            }

            // İkinci (ve diğer) ekranlarda görünen uygulamalar: toplam süreye eklenmez, "2. ekran" olarak ayrıca sayılır
            if (Native.GetSystemMetrics(80 /*SM_CMONITORS*/) > 1)
            {
                foreach (var info in SideApps(fgMon))
                {
                    if (fgExe != null && info[0].Equals(fgExe, StringComparison.OrdinalIgnoreCase)) continue;
                    lock (sync) { Add(Today.Side, info[0], dt); Remember(info); }
                }
            }
        }

        // Her ekranın en üstte görünen büyük penceresini bul (odaktaki ekran hariç)
        List<string[]> SideApps(IntPtr fgMon)
        {
            var result = new List<string[]>();
            var done = new HashSet<IntPtr>();
            if (fgMon != IntPtr.Zero) done.Add(fgMon);
            int monitors = Native.GetSystemMetrics(80);
            var cls = new StringBuilder(64);
            Native.EnumWindows((h, l) =>
            {
                if (done.Count >= monitors) return false;
                if (!Native.IsWindowVisible(h) || Native.IsIconic(h)) return true;
                int ex = Native.GetWindowLong(h, -20);
                if ((ex & 0x80) != 0 /*TOOLWINDOW*/ || (ex & 0x08000000) != 0 /*NOACTIVATE*/) return true;
                int cloaked;
                if (Native.DwmGetWindowAttribute(h, 14, out cloaked, 4) == 0 && cloaked != 0) return true;
                if (Native.GetWindowTextLength(h) == 0) return true;
                cls.Length = 0; Native.GetClassName(h, cls, 64);
                if (ShellClasses.Contains(cls.ToString())) return true;
                IntPtr mon = Native.MonitorFromWindow(h, 2);
                if (done.Contains(mon)) return true;
                Native.RECT r; if (!Native.GetWindowRect(h, out r)) return true;
                var mi = new Native.MONITORINFO(); mi.cbSize = Marshal.SizeOf(mi);
                if (!Native.GetMonitorInfo(mon, ref mi)) return true;
                var m = mi.rcWork;
                long ix = Math.Max(0, Math.Min(r.R, m.R) - Math.Max(r.L, m.L));
                long iy = Math.Max(0, Math.Min(r.B, m.B) - Math.Max(r.T, m.T));
                long area = (long)(m.R - m.L) * (m.B - m.T);
                if (area <= 0 || ix * iy < area * 0.3) return true; // ekranın en az %30'unu kaplamalı
                done.Add(mon);
                var info = Proc(h);
                if (info != null) result.Add(info);
                return true;
            }, IntPtr.Zero);
            return result;
        }

        void Remember(string[] info)
        {
            if (!Today.Names.ContainsKey(info[0])) Today.Names[info[0]] = Describe(info[0], info[1]);
            if (!Today.Paths.ContainsKey(info[0])) Today.Paths[info[0]] = info[1];
        }

        public void Save() { lock (sync) Store.Save(Day, Today); }

        void Tell(string kind, string title, string text) { if (Notice != null) Notice(kind, title, text); }

        void CheckBreak(bool active, double dt)
        {
            if (!active) { streak = streakTold = 0; return; }
            streak += dt;
            if (!Settings.BreakOn || streak - streakTold < Settings.BreakMinutes * 60) return;
            streakTold = streak;
            Tell("mola", "Biraz ara ver", Theme.Fmt(streak) + " boyunca aralıksız çalıştın. Kısa bir mola iyi gelir.");
        }

        void CheckLimits()
        {
            if (Settings.Limits.Count == 0) return;
            string day = Day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            foreach (var kv in Settings.Limits.ToList())
            {
                string stamp = day + "\t" + kv.Value + "\t" + kv.Key;
                if (Settings.FiredLimits.Contains(stamp)) continue;
                string name = kv.Key.Substring(2);
                double t; lock (sync) t = Agg.Of(Today, kv.Key[0], name);
                if (t < kv.Value * 60) continue;
                Settings.FiredLimits.RemoveWhere(x => !x.StartsWith(day));
                Settings.FiredLimits.Add(stamp); Settings.Save();
                Tell("limit", "Günlük limit doldu", name + " için koyduğun " + Theme.Fmt(kv.Value * 60) + " sınırına ulaştın.");
            }
        }

        // Yeni haftanın ilk kullanımında (pazartesi 06:00'dan sonra) geçen haftayı özetler
        void CheckWeek(DateTime now)
        {
            DateTime mon = Agg.Monday(now);
            string stamp = mon.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (Settings.WeekStamp == stamp || now < mon.AddHours(6)) return;
            bool first = Settings.WeekStamp.Length == 0; // ilk kurulumda hafta ortasında özet gösterme
            Settings.WeekStamp = stamp; Settings.Save();
            if (!Settings.WeeklyOn || (first && now.Date != mon)) return;
            string text = Agg.WeekSummary(mon.AddDays(-7));
            if (text != null) Tell("hafta", "Geçen haftanın özeti", text);
        }

        // Günlük hedef: %90 ve %100'de bir kez (gün + hedef başına) haber ver
        public event Action<int, double> GoalReached;
        void CheckGoal()
        {
            if (Settings.GoalMinutes <= 0 || GoalReached == null) return;
            double total; lock (sync) total = Today.Total;
            double goal = Settings.GoalMinutes * 60.0;
            string stamp = Settings.Stamp();
            if (total >= goal && Settings.Fired100 != stamp)
            {
                Settings.Fired100 = stamp; Settings.Fired90 = stamp; Settings.Save();
                GoalReached(100, total);
            }
            else if (total >= goal * 0.9 && total < goal && Settings.Fired90 != stamp)
            {
                Settings.Fired90 = stamp; Settings.Save();
                GoalReached(90, total);
            }
        }

        static void Add(Dictionary<string, double> d, string k, double v) { double c; d.TryGetValue(k, out c); d[k] = c + v; }

        // [exe adı, tam yol]
        string[] Proc(IntPtr h)
        {
            uint pid; Native.GetWindowThreadProcessId(h, out pid);
            if (pid == 0) return null;
            string[] r;
            if (pidCache.TryGetValue(pid, out r)) return r;
            string path = null;
            IntPtr hp = Native.OpenProcess(0x1000 /*QUERY_LIMITED_INFORMATION*/, false, pid);
            if (hp != IntPtr.Zero)
            {
                var sb = new StringBuilder(1024); int size = sb.Capacity;
                if (Native.QueryFullProcessImageName(hp, 0, sb, ref size)) path = sb.ToString();
                Native.CloseHandle(hp);
            }
            if (path == null) return null;
            // UWP / Mağaza uygulamaları ApplicationFrameHost içinde çalışır: asıl uygulamanın penceresini bul
            if (Path.GetFileName(path).Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
            {
                string[] inner = null;
                Native.EnumChildWindows(h, (c, l) =>
                {
                    uint cp; Native.GetWindowThreadProcessId(c, out cp);
                    if (cp != 0 && cp != pid) { inner = Proc(c); return inner == null; }
                    return true;
                }, IntPtr.Zero);
                return inner;
            }
            if (pidCache.Count > 300) pidCache.Clear();
            r = new[] { Path.GetFileName(path), path };
            pidCache[pid] = r;
            return r;
        }

        string Describe(string exe, string path)
        {
            string d;
            if (descCache.TryGetValue(exe, out d)) return d;
            d = null;
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(path);
                d = vi.FileDescription;
                if (string.IsNullOrWhiteSpace(d) || d.Length > 40) d = vi.ProductName;
            }
            catch { }
            if (string.IsNullOrWhiteSpace(d) || d.Length > 40) d = Path.GetFileNameWithoutExtension(exe);
            d = Tracker.CleanName(d);
            descCache[exe] = d;
            return d;
        }

        static string WindowTitle(IntPtr h)
        {
            var sb = new StringBuilder(512);
            Native.GetWindowText(h, sb, sb.Capacity);
            return sb.ToString();
        }

        public static string CleanName(string n)
        {
            n = (n ?? "").Trim();
            if (n.EndsWith(".Root", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 5);
            return n;
        }

        public void Shutdown() { Save(); Tabs.Stop(); }
    }

    // Site adlarını temizleme / gruplama
    static class SiteParse
    {
        static readonly System.Text.RegularExpressions.Regex Sep = new System.Text.RegularExpressions.Regex(@"\s+[-|·•—–]\s+");
        static readonly System.Text.RegularExpressions.Regex Count = new System.Text.RegularExpressions.Regex(@"^\(\d+\+?\)\s*");
        static readonly string[] BrowserNames = { "Google Chrome", "Microsoft Edge", "Brave", "Opera", "Vivaldi", "Mozilla Firefox" };
        // Bu sitelerde içerik (kanal / dizi / video) ayrıntısı tutulur; diğerlerinde tüm sayfalar tek site sayılır
        static readonly string[] DetailSites = { "youtube", "twitch", "netflix", "hbo", "max.com", "disney", "primevideo", "prime video", "blutv", "exxen", "tabii", "puhutv", "gain", "mubi", "kick", "spotify", "dailymotion", "vimeo", "tod" };
        static readonly Dictionary<string, string> Friendly = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) {
            {"youtube.com","YouTube"},{"youtu.be","YouTube"},{"github.com","GitHub"},{"bionluk.com","Bionluk"},{"claude.ai","Claude"},
            {"chatgpt.com","ChatGPT"},{"openai.com","OpenAI"},{"tradingview.com","TradingView"},{"google.com","Google"},{"mail.google.com","Gmail"},
            {"x.com","X"},{"twitter.com","X"},{"instagram.com","Instagram"},{"netflix.com","Netflix"},{"max.com","HBO Max"},{"hbomax.com","HBO Max"},
            {"twitch.tv","Twitch"},{"whatsapp.com","WhatsApp"},{"web.whatsapp.com","WhatsApp"},{"linkedin.com","LinkedIn"},{"reddit.com","Reddit"},
            {"stackoverflow.com","Stack Overflow"},{"disneyplus.com","Disney+"},{"primevideo.com","Prime Video"},{"spotify.com","Spotify"},
            {"open.spotify.com","Spotify"},{"kick.com","Kick"},{"binance.com","Binance"},{"vercel.com","Vercel"},{"supabase.com","Supabase"}};
        static readonly string[] TwoPart = { "com.tr", "net.tr", "org.tr", "gov.tr", "edu.tr", "gen.tr", "co.uk", "com.br", "co.jp", "com.au" };

        public static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
            {
                if (char.IsControl(c)) continue;
                var cat = char.GetUnicodeCategory(c);
                if (cat == UnicodeCategory.Format || cat == UnicodeCategory.PrivateUse) continue;
                sb.Append(char.IsWhiteSpace(c) ? ' ' : c);
            }
            string r = sb.ToString();
            while (r.Contains("  ")) r = r.Replace("  ", " ");
            return r.Trim();
        }

        // Pencere başlığından site + içerik: "(3) Video adı - YouTube - Google Chrome" -> ("~YouTube", "Video adı")
        public static void FromWindowTitle(string title, out string site, out string detail)
        {
            site = null; detail = null;
            string t = Sanitize(title);
            foreach (var b in BrowserNames)
                if (t.EndsWith(" - " + b)) { t = t.Substring(0, t.Length - b.Length - 3).Trim(); break; }
                else if (t == b) return;
            Split(t, out site, out detail);
            if (site != null) site = "~" + site;
        }

        static void Split(string t, out string site, out string detail)
        {
            site = null; detail = null;
            t = Count.Replace(Sanitize(t), "");
            if (t.Length == 0) return;
            var parts = Sep.Split(t).Select(x => x.Trim()).Where(x => x.Length > 0).ToArray();
            if (parts.Length >= 2) { site = parts[parts.Length - 1]; detail = string.Join(" · ", parts.Take(parts.Length - 1)); }
            else site = t;
            if (site.Length > 50) site = site.Substring(0, 50);
            if (detail != null && detail.Length > 90) detail = detail.Substring(0, 90);
        }

        public static bool WantsDetail(string site)
        {
            string s = (site ?? "").ToLowerInvariant();
            foreach (var d in DetailSites) if (s.Contains(d)) return true;
            return false;
        }

        // Kayıt anahtarından görünen site adı ve (eski kayıtlar için) içerik
        public static void Display(string key, out string name, out string detail)
        {
            detail = null;
            if (key.StartsWith("~")) { Split(key.Substring(1), out name, out detail); if (name == null) name = "?"; return; }
            string host = key.StartsWith("www.") ? key.Substring(4) : key;
            string f;
            if (Friendly.TryGetValue(host, out f)) { name = f; return; }
            var labels = host.Split('.');
            if (labels.Length > 2)
            {
                string last2 = labels[labels.Length - 2] + "." + labels[labels.Length - 1];
                int keep = TwoPart.Contains(last2) ? 3 : 2;
                host = string.Join(".", labels.Skip(labels.Length - keep));
            }
            name = Friendly.TryGetValue(host, out f) ? f : host;
        }
    }

    // ------------------------------------------------------------------ Arayüz

    static class Theme
    {
        public static readonly Color Bg = Color.FromArgb(14, 16, 21);
        public static readonly Color Card = Color.FromArgb(24, 27, 34);
        public static readonly Color Card2 = Color.FromArgb(36, 40, 50);
        public static readonly Color Line = Color.FromArgb(46, 51, 63);
        public static readonly Color Text = Color.FromArgb(234, 236, 242);
        public static readonly Color Muted = Color.FromArgb(139, 147, 167);
        public static readonly Color Accent = Color.FromArgb(124, 108, 255);
        public static readonly Color Accent2 = Color.FromArgb(56, 189, 248);
        public static readonly Color Red = Color.FromArgb(248, 113, 113);
        public static readonly Color Green = Color.FromArgb(52, 211, 153);
        public static readonly Color[] Palette = {
            Color.FromArgb(124,108,255), Color.FromArgb(56,189,248), Color.FromArgb(52,211,153), Color.FromArgb(251,191,36),
            Color.FromArgb(248,113,113), Color.FromArgb(244,114,182), Color.FromArgb(167,139,250), Color.FromArgb(45,212,191) };
        public static Color For(string s) { int h = 0; foreach (char c in s) h = unchecked(h * 31 + c); return Palette[(h & 0x7fffffff) % Palette.Length]; }
        public static Color A(Color c, int a) { return Color.FromArgb(a, c); }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            var p = new GraphicsPath();
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
        public static void Fill(Graphics g, Color c, RectangleF r, float rad) { using (var b = new SolidBrush(c)) using (var p = Round(r, rad)) g.FillPath(b, p); }

        public static string Fmt(double sec)
        {
            int s = (int)Math.Round(sec);
            int h = s / 3600, m = (s % 3600) / 60;
            if (h > 0) return m > 0 ? h + " sa " + m + " dk" : h + " sa";
            if (m > 0) return m + " dk";
            return s + " sn";
        }
    }

    class Row
    {
        public string Key, Name, Path;
        public double Focus, Side;
        public char Kind;            // A uygulama, S site, C kategori, D içerik
        public List<Row> Children;
        public double Sum { get { return Focus + Side; } }
    }

    class Summary
    {
        public List<Row> Apps = new List<Row>();
        public List<Row> Sites = new List<Row>();
        public List<Row> Cats = new List<Row>();
        public int Streak;
        public double Total, SideTotal, PrevTotal;
        public double[] Bars = new double[24];   // gün: 24 saat, aralık: günler
        public DateTime[] BarDays = new DateTime[1];
        public int ActiveDays, ElapsedDays;
        public double TodayTotal; public bool HasToday;
    }

    // Tamamen elle çizilen modern panel
    class Dashboard : Control
    {
        readonly Tracker tracker;
        public DateTime Day = DateTime.Today;
        public int Range = 1; // 1, 7, 30
        public int Tab;       // 0 uygulamalar, 1 siteler, 2 kategoriler, 3 sözler
        Summary sum = new Summary();
        readonly Dictionary<DateTime, DayData> cache = new Dictionary<DateTime, DayData>();
        readonly Dictionary<string, Bitmap> icons = new Dictionary<string, Bitmap>(StringComparer.OrdinalIgnoreCase);
        readonly List<KeyValuePair<RectangleF, Action>> hits = new List<KeyValuePair<RectangleF, Action>>();
        Point mouse = new Point(-1, -1);
        readonly HashSet<string> expanded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int scroll, listTop, listH, contentH;
        readonly float k;
        readonly Font fTitle, fBig, fH, fBody, fSmall, fTiny;
        static readonly CultureInfo TR = new CultureInfo("tr-TR");

        float S(float v) { return v * k; }

        public Dashboard(Tracker t, float scale)
        {
            tracker = t; k = scale;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Theme.Bg;
            fTitle = new Font("Segoe UI Semibold", 16f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fBig = new Font("Segoe UI Semibold", 42f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fH = new Font("Segoe UI Semibold", 15f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fBody = new Font("Segoe UI", 15f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fSmall = new Font("Segoe UI", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fTiny = new Font("Segoe UI", 12f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            Reload();
        }

        DayData LoadDay(DateTime d)
        {
            DayData dd;
            if (!cache.TryGetValue(d, out dd)) { dd = Store.Load(d); cache[d] = dd; }
            return dd;
        }

        // Gün: o gün. Hafta: pazartesi–pazar. Ay: ayın 1'i – son günü.
        DateTime PeriodStart()
        {
            if (Range == 7) return Day.AddDays(-(((int)Day.DayOfWeek + 6) % 7));
            if (Range == 30) return new DateTime(Day.Year, Day.Month, 1);
            return Day;
        }
        DateTime PeriodEnd()
        {
            if (Range == 7) return PeriodStart().AddDays(6);
            if (Range == 30) return PeriodStart().AddMonths(1).AddDays(-1);
            return Day;
        }
        DateTime Shift(int dir)
        {
            if (Range == 7) return Day.AddDays(7 * dir);
            if (Range == 30) { var m = new DateTime(Day.Year, Day.Month, 1).AddMonths(dir); return dir > 0 ? m : m.AddMonths(1).AddDays(-1); }
            return Day.AddDays(dir);
        }
        bool CanNext { get { return PeriodEnd() < DateTime.Today; } }

        public void Reload()
        {
            var s = new Summary();
            var apps = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            var sites = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            DateTime start = PeriodStart(), end = PeriodEnd();
            int days = (end - start).Days + 1;
            s.Bars = Range == 1 ? new double[24] : new double[days];
            s.BarDays = new DateTime[days];
            for (int i = 0; i < days; i++)
            {
                var d = start.AddDays(i);
                s.BarDays[i] = d;
                if (d > DateTime.Today) continue; // dönemin henüz gelmemiş günleri
                s.ElapsedDays++;
                bool live = d == tracker.Day;
                if (live) Monitor.Enter(tracker.Sync);
                try
                {
                    DayData dd = live ? tracker.Today : LoadDay(d);
                    double tot = dd.Total;
                    s.Total += tot;
                    if (d == DateTime.Today) { s.TodayTotal = tot; s.HasToday = true; }
                    if (tot > 60) s.ActiveDays++;
                    if (Range == 1) { if (dd.HasHours) Array.Copy(dd.Hours, s.Bars, 24); }
                    else s.Bars[i] = tot;
                    foreach (var kv in dd.Apps) Get(apps, dd, kv.Key).Focus += kv.Value;
                    foreach (var kv in dd.Side) Get(apps, dd, kv.Key).Side += kv.Value;
                    foreach (var kv in dd.Sites)
                    {
                        string nm, det; SiteParse.Display(kv.Key, out nm, out det);
                        var r = SiteRow(sites, nm);
                        r.Focus += kv.Value;
                        if (det != null && SiteParse.WantsDetail(nm)) AddChild(r, det, kv.Value);
                    }
                    foreach (var kv in dd.Details)
                    {
                        int x = kv.Key.IndexOf('\u001f'); if (x < 0) continue;
                        string nm, det; SiteParse.Display(kv.Key.Substring(0, x), out nm, out det);
                        AddChild(SiteRow(sites, nm), SiteParse.Sanitize(kv.Key.Substring(x + 1)), kv.Value);
                    }
                }
                finally { if (live) Monitor.Exit(tracker.Sync); }
            }
            if (Range == 1) s.PrevTotal = LoadDay(Day.AddDays(-1)).Total;
            // aynı ada sahip uygulamaları birleştir
            var merged = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            foreach (var r in apps.Values)
            {
                Row m; if (!merged.TryGetValue(r.Name, out m)) { m = new Row { Key = r.Key, Name = r.Name, Path = r.Path, Kind = 'A' }; merged[r.Name] = m; }
                m.Focus += r.Focus; m.Side += r.Side; if (m.Path == null) m.Path = r.Path;
            }
            s.Apps = merged.Values.Where(r => r.Sum >= 5).OrderByDescending(r => r.Focus).ThenByDescending(r => r.Side).ToList();
            s.Sites = sites.Values.Where(r => r.Sum >= 5).OrderByDescending(r => r.Focus).ToList();
            foreach (var r in s.Sites)
                if (r.Children != null)
                {
                    r.Children = r.Children.Where(c => c.Focus >= 5).OrderByDescending(c => c.Focus).ToList();
                    if (r.Children.Count == 0) r.Children = null;
                }
            s.SideTotal = s.Apps.Sum(r => r.Side);
            s.Cats = BuildCats(merged.Values, sites.Values);
            if (Settings.GoalMinutes > 0) s.Streak = Agg.Streak(tracker.Today, tracker.Day, LoadDay);
            sum = s;
            Invalidate();
        }

        // Tarayıcı süresi sitelere göre dağıtılır; sitesi bilinmeyen kısım tarayıcının kendi kategorisine yazılır
        static List<Row> BuildCats(IEnumerable<Row> apps, IEnumerable<Row> sites)
        {
            var cats = new Dictionary<string, Row>(StringComparer.OrdinalIgnoreCase);
            Action<string, Row> put = (cat, item) =>
            {
                Row c; if (!cats.TryGetValue(cat, out c)) { c = new Row { Key = cat, Name = cat, Kind = 'C', Children = new List<Row>() }; cats[cat] = c; }
                c.Focus += item.Focus; c.Children.Add(item);
            };
            double inSites = 0;
            foreach (var r in sites) { inSites += r.Focus; put(Categories.Of('S', r.Name), new Row { Key = r.Key, Name = r.Name, Kind = 'S', Focus = r.Focus }); }
            foreach (var r in apps.OrderByDescending(x => x.Focus))
            {
                double f = r.Focus;
                if (Tracker.IsBrowser(r.Key)) { double cut = Math.Min(f, inSites); inSites -= cut; f -= cut; }
                if (f >= 1) put(Categories.Of('A', r.Name), new Row { Key = r.Key, Name = r.Name, Kind = 'A', Focus = f, Path = r.Path });
            }
            foreach (var c in cats.Values) c.Children = c.Children.Where(x => x.Focus >= 5).OrderByDescending(x => x.Focus).ToList();
            return cats.Values.Where(c => c.Focus >= 5).OrderByDescending(c => c.Focus).ToList();
        }

        static Row SiteRow(Dictionary<string, Row> d, string name)
        {
            Row r; if (!d.TryGetValue(name, out r)) { r = new Row { Key = name, Name = name, Kind = 'S' }; d[name] = r; }
            return r;
        }

        static void AddChild(Row parent, string name, double v)
        {
            if (string.IsNullOrEmpty(name)) return;
            if (parent.Children == null) parent.Children = new List<Row>();
            var c = parent.Children.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (c == null) { c = new Row { Key = name, Name = name, Kind = 'D' }; parent.Children.Add(c); }
            c.Focus += v;
        }

        static Row Get(Dictionary<string, Row> d, DayData dd, string key)
        {
            Row r;
            string p; dd.Paths.TryGetValue(key, out p);
            if (!d.TryGetValue(key, out r))
            {
                r = new Row { Key = key, Name = Agg.AppName(dd, key), Path = p, Kind = 'A' };
                d[key] = r;
            }
            else if (r.Path == null) r.Path = p;
            return r;
        }

        Bitmap IconFor(Row r)
        {
            Bitmap b;
            if (icons.TryGetValue(r.Key, out b)) return b;
            b = null;
            string path = r.Path;
            if (path == null || !File.Exists(path)) path = RunningPath(r.Key) ?? path;
            if (path != null)
            {
                b = StoreLogo(path); // Microsoft Store (MSIX) uygulamaları: paket logosu
                if (b == null)
                    try { if (File.Exists(path)) using (var ic = Icon.ExtractAssociatedIcon(path)) if (ic != null) b = ic.ToBitmap(); }
                    catch { }
            }
            icons[r.Key] = b;
            return b;
        }

        // Kayıtta yol yoksa, çalışan süreçten yolu bul
        static string RunningPath(string exe)
        {
            try
            {
                foreach (var p in Process.GetProcessesByName(System.IO.Path.GetFileNameWithoutExtension(exe)))
                {
                    using (p)
                    {
                        IntPtr hp = Native.OpenProcess(0x1000, false, (uint)p.Id);
                        if (hp == IntPtr.Zero) continue;
                        var sb = new StringBuilder(1024); int size = sb.Capacity;
                        bool ok = Native.QueryFullProcessImageName(hp, 0, sb, ref size);
                        Native.CloseHandle(hp);
                        if (ok) return sb.ToString();
                    }
                }
            }
            catch { }
            return null;
        }

        static Bitmap StoreLogo(string exePath)
        {
            try
            {
                const string marker = @"\WindowsApps\";
                int i = exePath.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (i < 0) return null;
                int j = exePath.IndexOf('\\', i + marker.Length);
                if (j < 0) return null;
                string root = exePath.Substring(0, j);
                string manifest = System.IO.Path.Combine(root, "AppxManifest.xml");
                if (!File.Exists(manifest)) return null;
                string xml = File.ReadAllText(manifest);
                string logo = null;
                foreach (var pat in new[] { "Square44x44Logo=\"([^\"]+)\"", "Square150x150Logo=\"([^\"]+)\"", "<Logo>([^<]+)</Logo>" })
                {
                    var m = System.Text.RegularExpressions.Regex.Match(xml, pat);
                    if (m.Success) { logo = m.Groups[1].Value; break; }
                }
                if (logo == null) return null;
                string full = System.IO.Path.Combine(root, logo.Replace('/', '\\'));
                string dir = System.IO.Path.GetDirectoryName(full), stem = System.IO.Path.GetFileNameWithoutExtension(full), ext = System.IO.Path.GetExtension(full);
                if (!Directory.Exists(dir)) return null;
                string best = null; int bestScore = -1;
                foreach (var f in Directory.GetFiles(dir, stem + "*" + ext))
                {
                    string n = System.IO.Path.GetFileName(f).ToLowerInvariant();
                    int sc = 10;
                    if (n.Contains("contrast")) continue;
                    var ts = System.Text.RegularExpressions.Regex.Match(n, @"targetsize-(\d+)");
                    if (ts.Success) { int sz = int.Parse(ts.Groups[1].Value); sc = 80 - Math.Abs(sz - 48) / 2; if (n.Contains("unplated")) sc += 10; }
                    else if (n.Contains("scale-200")) sc = 60; else if (n.Contains("scale-150")) sc = 55; else if (n.Contains("scale-100")) sc = 50;
                    if (sc > bestScore) { bestScore = sc; best = f; }
                }
                if (best == null && File.Exists(full)) best = full;
                if (best == null) return null;
                using (var fs = File.OpenRead(best)) using (var img = Image.FromStream(fs)) return new Bitmap(img, 48, 48);
            }
            catch { return null; }
        }

        public void Go(int range, DateTime day)
        {
            Range = range;
            Day = day > DateTime.Today ? DateTime.Today : day;
            scroll = 0;
            Reload();
        }

        // --------------------------------------------------------------- çizim
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Theme.Bg);
            hits.Clear();
            float W = ClientSize.Width, pad = S(24), cw = Math.Min(W - pad * 2, S(1240)), x0 = (W - cw) / 2;
            float y = S(18);

            // Üst satır: başlık + aralık seçici
            Theme.Fill(g, Theme.Accent, new RectangleF(x0, y + S(9), S(10), S(10)), S(5));
            DrawText(g, "Ekran Süresi", fTitle, Theme.Text, x0 + S(18), y + S(3));
            string[] segs = { "Gün", "Hafta", "Ay" }; int[] vals = { 1, 7, 30 };
            float segW = S(72), segH = S(30), sx = x0 + cw - segW * 3 - S(8);
            Theme.Fill(g, Theme.Card, new RectangleF(sx, y - S(2), segW * 3 + S(8), segH + S(8)), S(12));
            for (int i = 0; i < 3; i++)
            {
                var r = new RectangleF(sx + S(4) + i * segW, y + S(2), segW, segH);
                bool on = Range == vals[i];
                if (on) Theme.Fill(g, Theme.Card2, r, S(9));
                else if (r.Contains(mouse)) Theme.Fill(g, Theme.A(Theme.Card2, 110), r, S(9));
                Center(g, segs[i], fSmall, on ? Theme.Text : Theme.Muted, r);
                int v = vals[i];
                Hit(r, () => Go(v, Day));
            }
            y += S(56);

            // Tarih gezinme
            string dateText;
            if (Range == 1) dateText = Day == DateTime.Today ? "Bugün, " + Day.ToString("d MMMM", TR) : Day == DateTime.Today.AddDays(-1) ? "Dün, " + Day.ToString("d MMMM", TR) : Day.ToString("d MMMM yyyy, dddd", TR);
            else if (Range == 7) dateText = PeriodStart().ToString("d MMM", TR) + " – " + PeriodEnd().ToString("d MMM yyyy", TR) + (PeriodEnd() >= DateTime.Today && PeriodStart() <= DateTime.Today ? "  (bu hafta)" : "");
            else dateText = Day.ToString("MMMM yyyy", TR) + (Day.Year == DateTime.Today.Year && Day.Month == DateTime.Today.Month ? "  (bu ay)" : "");
            NavBtn(g, new RectangleF(x0, y, S(32), S(32)), "‹", true, () => Go(Range, Shift(-1)));
            NavBtn(g, new RectangleF(x0 + S(38), y, S(32), S(32)), "›", Range == 1 ? Day < DateTime.Today : CanNext, () => Go(Range, Shift(1)));
            DrawText(g, dateText, fH, Theme.Text, x0 + S(84), y + S(5));
            if (Range == 1 ? Day != DateTime.Today : CanNext)
            {
                float tw = TextRenderer.MeasureText(dateText, fH).Width;
                var tb = new RectangleF(x0 + S(94) + tw, y + S(3), S(66), S(26));
                Theme.Fill(g, tb.Contains(mouse) ? Theme.A(Theme.Accent, 90) : Theme.A(Theme.Accent, 50), tb, S(13));
                Center(g, "Bugün", fTiny, Theme.Text, tb);
                Hit(tb, () => Go(Range, DateTime.Today));
            }
            var bSet = new RectangleF(x0 + cw - S(82), y, S(82), S(32));
            var bXls = new RectangleF(bSet.X - S(126), y, S(118), S(32));
            ToolBtn(g, bSet, "Ayarlar", () => { if (Dialogs.Show(() => new SettingsDialog())) Reload(); });
            ToolBtn(g, bXls, "Excel'e aktar", Export);
            y += S(46);

            // Büyük kart: toplam + grafik
            // küçük pencerede listeye yer kalsın diye grafik kısalır
            float cardH = Math.Max(S(190), Math.Min(S(260), ClientSize.Height - S(560)));
            var card = new RectangleF(x0, y, cw, cardH);
            Theme.Fill(g, Theme.Card, card, S(18));
            float ix = card.X + S(22), iy = card.Y + S(18);
            DrawText(g, Range == 1 ? "Toplam ekran süresi" : "Günlük ortalama", fSmall, Theme.Muted, ix, iy);
            double big = Range == 1 ? sum.Total : sum.Total / Math.Max(1, sum.ElapsedDays);
            DrawText(g, Theme.Fmt(big), fBig, Theme.Text, ix - S(3), iy + S(14));
            if (Range > 1)
            {
                string info = "Toplam " + Theme.Fmt(sum.Total) + "  ·  " + sum.ElapsedDays + " günün ortalaması";
                float lx2 = ix;
                if (sum.HasToday && big >= 60)
                {
                    // bugünü dönemin günlük ortalamasıyla karşılaştır
                    double pct = (sum.TodayTotal - big) / big * 100;
                    string t = (pct >= 0 ? "▲ %" : "▼ %") + Math.Abs(Math.Round(pct)).ToString("0") + " bugün ortalamanın " + (pct >= 0 ? "üstünde" : "altında");
                    DrawText(g, t, fSmall, pct >= 0 ? Color.FromArgb(251, 146, 60) : Theme.Green, lx2, iy + S(72));
                    lx2 += TextRenderer.MeasureText(t, fSmall).Width + S(14);
                    info = "·   " + info;
                }
                DrawText(g, info, fSmall, Theme.Muted, lx2, iy + S(72));
            }
            else if (sum.PrevTotal > 60)
            {
                double pct = (sum.Total - sum.PrevTotal) / sum.PrevTotal * 100;
                string t = (pct >= 0 ? "▲ %" : "▼ %") + Math.Abs(Math.Round(pct)).ToString("0") + (pct >= 0 ? " dünden fazla" : " dünden az");
                DrawText(g, t, fSmall, pct >= 0 ? Color.FromArgb(251, 146, 60) : Theme.Green, ix, iy + S(72));
            }
            {
                // hedef göstergesi (sağ üst)
                float gw = S(240), gx = card.Right - S(22) - gw, gy = card.Y + S(20);
                var gr = new RectangleF(gx - S(10), gy - S(8), gw + S(20), S(84));
                if (gr.Contains(mouse)) Theme.Fill(g, Theme.Card2, gr, S(12));
                Hit(gr, () => { if (GoalSetDialog.ShowOnce()) Reload(); });
                if (Settings.GoalMinutes > 0)
                {
                    double goal = Settings.GoalMinutes * 60.0;
                    double val = Range == 1 ? sum.Total : big;
                    double ratio = val / goal;
                    string head = (Range == 1 ? "Günlük hedef " : "Ortalama / hedef ") + Theme.Fmt(goal);
                    RightText(g, head, fTiny, Theme.Muted, new RectangleF(gx, gy, gw, S(18)));
                    Color bc = ratio >= 1 ? Color.FromArgb(248, 113, 113) : ratio >= 0.9 ? Color.FromArgb(251, 191, 36) : Theme.Green;
                    RightText(g, "%" + Math.Round(ratio * 100).ToString("0") + (ratio >= 1 ? "  · doldu" : "  · kalan " + Theme.Fmt(goal - val)), fH, bc, new RectangleF(gx, gy + S(18), gw, S(22)));
                    Theme.Fill(g, Theme.Card2, new RectangleF(gx, gy + S(44), gw, S(6)), S(3));
                    Theme.Fill(g, bc, new RectangleF(gx, gy + S(44), Math.Max(S(6), (float)(gw * Math.Min(1, ratio))), S(6)), S(3));
                }
                if (Settings.GoalMinutes > 0)
                    RightText(g, sum.TodayTotal > Settings.GoalMinutes * 60.0 && sum.HasToday ? "Bugün hedefini aştın, seri sıfırlandı" : sum.Streak > 0 ? sum.Streak + " gündür hedefini aşmadın" : "Seri bugün başlıyor",
                        fTiny, sum.Streak > 0 ? Theme.Green : Theme.Muted, new RectangleF(gx, gy + S(55), gw, S(18)));
                else
                {
                    RightText(g, "Günlük hedef yok", fTiny, Theme.Muted, new RectangleF(gx, gy, gw, S(18)));
                    RightText(g, "+ Hedef koy", fH, Theme.Accent, new RectangleF(gx, gy + S(18), gw, S(22)));
                }
            }
            DrawChart(g, new RectangleF(card.X + S(22), card.Y + S(112), card.Width - S(44), cardH - S(130)));
            y += cardH + S(14);

            // Küçük kartlar
            float gap = S(12), sw = (cw - gap * 2) / 3, sh = S(86);
            var top = sum.Apps.OrderByDescending(r => r.Focus).FirstOrDefault();
            StatCard(g, new RectangleF(x0, y, sw, sh), "En çok kullanılan", top != null ? top.Name : "—", top != null ? Theme.Fmt(top.Focus) : "", Theme.Accent);
            if (Range == 1)
            {
                int peak = -1; double pv = 0;
                for (int h = 0; h < 24; h++) if (sum.Bars[h] > pv) { pv = sum.Bars[h]; peak = h; }
                StatCard(g, new RectangleF(x0 + sw + gap, y, sw, sh), "En yoğun saat", peak >= 0 ? peak.ToString("00") + ":00 – " + ((peak + 1) % 24).ToString("00") + ":00" : "—", peak >= 0 ? Theme.Fmt(pv) : "", Theme.Accent2);
            }
            else
            {
                int best = -1; double bv = 0;
                for (int i = 0; i < sum.Bars.Length; i++) if (sum.Bars[i] > bv) { bv = sum.Bars[i]; best = i; }
                StatCard(g, new RectangleF(x0 + sw + gap, y, sw, sh), "En yoğun gün", best >= 0 ? sum.BarDays[best].ToString("d MMMM ddd", TR) : "—", best >= 0 ? Theme.Fmt(bv) : "", Theme.Accent2);
            }
            StatCard(g, new RectangleF(x0 + (sw + gap) * 2, y, sw, sh), "2. ekranda açık", sum.SideTotal >= 60 ? Theme.Fmt(sum.SideTotal) : "—", "toplama eklenmez", Theme.Green);
            y += sh + S(22);

            // Sekmeler
            string[] tabs = { "Uygulamalar", "Siteler", "Kategoriler", "Sözlerim" };
            float tx = x0;
            for (int i = 0; i < tabs.Length; i++)
            {
                float w = TextRenderer.MeasureText(tabs[i], fH).Width;
                var r = new RectangleF(tx, y, w, S(30));
                DrawText(g, tabs[i], fH, Tab == i ? Theme.Text : (r.Contains(mouse) ? Theme.A(Theme.Text, 200) : Theme.Muted), tx, y);
                if (Tab == i) Theme.Fill(g, Theme.Accent, new RectangleF(tx, y + S(27), w, S(3)), S(1.5f));
                int v = i; Hit(r, () => { Tab = v; scroll = 0; Invalidate(); });
                tx += w + S(22);
            }
            if (Tab == 0 && sum.SideTotal >= 60)
            {
                float lx = x0 + cw - S(175);
                Theme.Fill(g, Theme.Accent, new RectangleF(lx, y + S(8), S(10), S(10)), S(3));
                DrawText(g, "Aktif", fTiny, Theme.Muted, lx + S(15), y + S(4));
                Theme.Fill(g, Theme.A(Theme.Accent, 120), new RectangleF(lx + S(60), y + S(8), S(10), S(10)), S(3));
                DrawText(g, "2. ekranda açık", fTiny, Theme.Muted, lx + S(75), y + S(4));
            }
            y += S(40);
            using (var pen = new Pen(Theme.Line)) g.DrawLine(pen, x0, y - S(6), x0 + cw, y - S(6));

            // Liste (kaydırılabilir)
            listTop = (int)y; listH = (int)(ClientSize.Height - y - S(36));
            if (Tab == 3) { DrawVows(g, x0, cw, W); DrawFoot(g, x0, cw); return; }
            var rows = Tab == 0 ? sum.Apps : Tab == 1 ? sum.Sites : sum.Cats;
            var vis = new List<KeyValuePair<Row, bool>>(); // (satır, alt satır mı)
            foreach (var r0 in rows)
            {
                vis.Add(new KeyValuePair<Row, bool>(r0, false));
                if (Tab > 0 && r0.Children != null && expanded.Contains(Tab + r0.Name))
                    foreach (var c in r0.Children.Take(25)) vis.Add(new KeyValuePair<Row, bool>(c, true));
            }
            float rh = S(58), crh = S(40);
            contentH = (int)vis.Sum(v => v.Value ? crh : rh);
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, contentH - listH)));
            var clip = new RectangleF(0, listTop, W, Math.Max(0, listH));
            g.SetClip(clip);
            double max = rows.Count > 0 ? rows.Max(r => r.Sum) : 1;
            double basis = Tab == 0 ? Math.Max(1, sum.Total) : Math.Max(1, rows.Sum(r => r.Focus));
            if (rows.Count == 0)
                Center(g, Tab == 0 ? "Bu aralıkta kayıt yok." : Tab == 1 ? "Bu aralıkta site kaydı yok." : "Bu aralıkta kayıt yok.",
                    fBody, Theme.Muted, new RectangleF(x0, listTop, cw, S(80)));
            float ry = listTop - scroll;
            Row parent = null;
            foreach (var v in vis)
            {
                var r = v.Key; bool child = v.Value;
                float h = child ? crh : rh;
                if (!child) parent = r;
                float cy = ry; ry += h;
                if (cy + h < listTop || cy > listTop + listH) continue;
                var rr = new RectangleF(x0, cy + S(3), cw, h - S(6));
                bool hov = rr.Contains(mouse) && clip.Contains(mouse);
                float timeW = S(170), right = x0 + cw - S(34);
                Color catCol = Tab == 2 ? Categories.ColorOf(parent.Name) : Theme.Accent2;
                if (child)
                {
                    if (hov) Theme.Fill(g, Theme.A(Theme.Card, 160), rr, S(10));
                    float nx2 = x0 + S(58), barW2 = right - nx2 - timeW - S(16);
                    using (var pen = new Pen(Theme.Line, S(2))) g.DrawLine(pen, x0 + S(27), cy, x0 + S(27), cy + h);
                    DrawTextClip(g, r.Name + (Tab == 2 && r.Kind == 'S' ? "  (site)" : Tab == 2 && Tracker.IsBrowser(r.Key) ? "  (site bilinmiyor)" : ""), fSmall, Theme.A(Theme.Text, 220), new RectangleF(nx2, cy + S(5), barW2, S(20)));
                    double pmax = parent != null && parent.Children.Count > 0 ? parent.Children[0].Focus : 1;
                    float fw2 = (float)(barW2 * r.Focus / Math.Max(1, pmax));
                    Theme.Fill(g, Theme.Card2, new RectangleF(nx2, cy + S(27), barW2, S(4)), S(2));
                    if (fw2 > 0.5f) Theme.Fill(g, Theme.A(catCol, 170), new RectangleF(nx2, cy + S(27), Math.Max(S(4), fw2), S(4)), S(2));
                    RightText(g, Theme.Fmt(r.Focus), fSmall, Theme.A(Theme.Text, 220), new RectangleF(right - timeW, cy + S(11), timeW, S(20)));
                    if (r.Kind != 'D') MoreBtn(g, r, x0 + cw, cy, h, clip);
                    continue;
                }
                if (hov) Theme.Fill(g, Theme.Card, rr, S(12));
                if (Tab < 2) MoreBtn(g, r, x0 + cw, cy, h, clip); // satır tıklamasından önce eklenir
                bool hasKids = Tab > 0 && r.Children != null && r.Children.Count > 0;
                if (hasKids)
                {
                    string nm = Tab + r.Name;
                    var hitR = RectangleF.Intersect(rr, clip);
                    Hit(hitR, () => { if (!expanded.Remove(nm)) expanded.Add(nm); Invalidate(); });
                }
                float icx = x0 + S(10), icy = cy + (h - S(34)) / 2;
                var ib = Tab == 0 ? IconFor(r) : null;
                string disp = r.Name;
                var col = Tab == 2 ? catCol : Theme.For(disp);
                var icr = new RectangleF(icx, icy, S(34), S(34));
                if (ib != null)
                {
                    Theme.Fill(g, Theme.Card2, icr, S(10));
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(ib, icx + S(5), icy + S(5), S(24), S(24));
                }
                else
                {
                    Theme.Fill(g, Theme.A(col, 45), icr, S(10));
                    Center(g, disp.Length > 0 ? disp.Substring(0, 1).ToUpper(TR) : "?", fH, col, icr);
                }
                float nx = icx + S(48);
                float barW = right - nx - timeW - S(16);
                int lim = 0; if (Tab < 2) Settings.Limits.TryGetValue(Settings.ItemKey(r.Kind, r.Name), out lim);
                bool over = lim > 0 && Range == 1 && r.Focus >= lim * 60;
                string label = disp;
                if (hasKids) label += expanded.Contains(Tab + r.Name) ? "  ▾" : "  ▸";
                DrawTextClip(g, label, fBody, Theme.Text, new RectangleF(nx, cy + S(9), barW, S(22)));
                if (lim > 0)
                {
                    float lx = nx + TextRenderer.MeasureText(label, fBody).Width + S(6);
                    DrawTextClip(g, (over ? "limit doldu: " : "limit ") + Theme.Fmt(lim * 60), fTiny, over ? Theme.Red : Theme.Muted, new RectangleF(lx, cy + S(12), Math.Max(0, nx + barW - lx), S(20)));
                }
                float by = cy + S(37), bh = S(6);
                Theme.Fill(g, Theme.Card2, new RectangleF(nx, by, barW, bh), bh / 2);
                float fw = (float)(barW * r.Focus / max), sw2 = (float)(barW * r.Side / max);
                var bc = over ? Theme.Red : Tab == 0 ? Theme.Accent : catCol;
                if (sw2 > 0.5f) Theme.Fill(g, Theme.A(bc, 120), new RectangleF(nx, by, Math.Max(bh, fw + sw2), bh), bh / 2);
                if (fw > 0.5f) Theme.Fill(g, bc, new RectangleF(nx, by, Math.Max(bh, fw), bh), bh / 2);
                var tr2 = new RectangleF(right - timeW, cy + S(8), timeW, S(24));
                RightText(g, r.Focus >= 1 ? Theme.Fmt(r.Focus) : "—", fH, Theme.Text, tr2);
                string sub = r.Focus >= 1 ? "%" + Math.Round(r.Focus / basis * 100).ToString("0") : "";
                if (r.Side >= 60) sub += (sub.Length > 0 ? " · " : "") + "+" + Theme.Fmt(r.Side) + " 2. ekran";
                if (hasKids) sub = r.Children.Count + (Tab == 1 ? " içerik · " : " öğe · ") + sub;
                RightText(g, sub, fTiny, Theme.Muted, new RectangleF(tr2.X - S(110), cy + S(32), timeW + S(110), S(20)));
            }
            g.ResetClip();
            DrawScroll(g, W);
            DrawFoot(g, x0, cw);
        }

        void DrawScroll(Graphics g, float W)
        {
            if (contentH <= listH || listH <= 0) return;
            float th = Math.Max(S(30), listH * (float)listH / contentH);
            float ty = listTop + (listH - th) * scroll / (float)(contentH - listH);
            Theme.Fill(g, Theme.Line, new RectangleF(W - S(9), ty, S(4), th), S(2));
        }

        void DrawFoot(Graphics g, float x0, float cw)
        {
            string foot = (tracker.Tabs.Connected ? "● Chrome eklentisi bağlı" : "○ Chrome eklentisi bağlı değil") +
                "   ·   5 dk hareketsizlik sayılmaz   ·   ← → gün değiştir, Esc gizle" + (Tab == 1 || Tab == 2 ? "   ·   ▸ olan satıra tıkla: ayrıntı" : "");
            DrawTextClip(g, foot, fTiny, Theme.A(Theme.Muted, 170), new RectangleF(x0, ClientSize.Height - S(28), cw, S(20)));
        }

        // Sözlerim: hedef dolunca çıkan pencerede hangi düğmeye kaç kez basıldı, yüzde kaçı tutuldu
        void DrawVows(Graphics g, float x0, float cw, float W)
        {
            var all = tracker.Vows.All;
            float bh = S(66), hh = S(34);
            contentH = (int)(S(26) + bh * 3 + S(40) + Math.Max(1, all.Count) * hh);
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, contentH - listH)));
            g.SetClip(new RectangleF(0, listTop, W, Math.Max(0, listH)));
            float y = listTop - scroll;
            DrawTextClip(g, "Tüm zamanlar. Seçimden sonraki 10 dakikada bilgisayar kapanırsa ya da uyursa \"kapandı\" sayılır.", fTiny, Theme.Muted, new RectangleF(x0, y + S(2), cw, S(18)));
            y += S(26);
            string[] names = { Promises.Label(true), Promises.Label(false), "Toplam" };
            for (int i = 0; i < 3; i++)
            {
                var list = i == 2 ? all : all.Where(v => v.Stop == (i == 0)).ToList();
                int kept = list.Count(v => v.State == PromiseState.Kept), broken = list.Count(v => v.State == PromiseState.Broken);
                int wait = list.Count(v => v.State == PromiseState.Pending), unk = list.Count(v => v.State == PromiseState.Unknown), done = kept + broken;
                int pct = done > 0 ? (int)Math.Round(100.0 * kept / done) : 0;
                float rx = x0 + S(10), rw = cw - S(20);
                DrawText(g, names[i], fH, Theme.Text, rx, y + S(6));
                float nw = TextRenderer.MeasureText(names[i], fH).Width;
                DrawText(g, list.Count + " kez", fSmall, Theme.Muted, rx + nw + S(8), y + S(8));
                RightText(g, done > 0 ? "%" + pct + " tutuldu  ·  %" + (100 - pct) + " tutulmadı" : "henüz sonuç yok", fH, done == 0 ? Theme.Muted : pct >= 50 ? Theme.Green : Theme.Red, new RectangleF(rx + rw / 2, y + S(6), rw / 2, S(22)));
                Theme.Fill(g, done > 0 ? Theme.A(Theme.Red, 170) : Theme.Card2, new RectangleF(rx, y + S(32), rw, S(6)), S(3));
                if (kept > 0) Theme.Fill(g, Theme.Green, new RectangleF(rx, y + S(32), Math.Max(S(6), rw * kept / done), S(6)), S(3));
                DrawText(g, kept + " tutuldu  ·  " + broken + " tutulmadı" + (wait > 0 ? "  ·  " + wait + " bekliyor" : "") + (unk > 0 ? "  ·  " + unk + " bilinmiyor" : ""), fTiny, Theme.Muted, rx, y + S(42));
                y += bh;
            }
            DrawText(g, "Geçmiş", fH, Theme.Text, x0 + S(10), y + S(12));
            y += S(40);
            if (all.Count == 0) DrawTextClip(g, "Günlük hedefin dolup bir düğmeye bastığında burada listelenecek.", fSmall, Theme.Muted, new RectangleF(x0 + S(10), y + S(6), cw - S(20), S(20)));
            for (int i = all.Count - 1; i >= 0; i--)
            {
                var v = all[i];
                if (y + hh >= listTop && y <= listTop + listH)
                {
                    if ((all.Count - 1 - i) % 2 == 0) Theme.Fill(g, Theme.A(Theme.Card, 170), new RectangleF(x0, y + S(1), cw, hh - S(2)), S(8));
                    DrawText(g, v.At.ToString("d MMM yyyy  HH:mm", TR), fSmall, Theme.Muted, x0 + S(10), y + S(8));
                    DrawText(g, Promises.Label(v.Stop), fSmall, Theme.Text, x0 + S(170), y + S(8));
                    var c = v.State == PromiseState.Kept ? Theme.Green : v.State == PromiseState.Broken ? Theme.Red : Theme.Muted;
                    RightText(g, Promises.Label(v.State), fSmall, c, new RectangleF(x0 + cw - S(130), y + S(8), S(120), S(20)));
                }
                y += hh;
            }
            g.ResetClip();
            DrawScroll(g, W);
        }

        void DrawChart(Graphics g, RectangleF r)
        {
            var bars = sum.Bars; int n = bars.Length;
            double max = Math.Max(bars.Length > 0 ? bars.Max() : 0, 1);
            double step;
            if (Range == 1) { step = 1800; max = 3600; } // bir saatlik dilim en fazla 1 saat olabilir
            else { step = max <= 2 * 3600 ? 1800 : max <= 6 * 3600 ? 3600 : max <= 12 * 3600 ? 2 * 3600 : 4 * 3600; max = Math.Max(max, 3600); }
            max = Math.Ceiling(max / step) * step;
            float labelH = S(20), ch = r.Height - labelH, axisW = S(46);
            float cx = r.X, cwid = r.Width - axisW;
            using (var pen = new Pen(Theme.Line, 1) { DashStyle = DashStyle.Dot })
                for (double v = step; v <= max + 1; v += step)
                {
                    float yy = r.Y + ch - (float)(v / max) * ch;
                    g.DrawLine(pen, cx, yy, cx + cwid, yy);
                    DrawText(g, v >= 3600 ? (v / 3600).ToString("0.#", TR) + " sa" : (v / 60).ToString("0") + " dk", fTiny, Theme.Muted, cx + cwid + S(8), yy - S(8));
                }
            float slot = cwid / n, bw = Math.Max(S(3), slot * 0.6f);
            int hover = -1;
            for (int i = 0; i < n; i++)
            {
                float bx = cx + i * slot + (slot - bw) / 2;
                float bhh = (float)(Math.Min(bars[i], max) / max) * ch;
                var hitR = new RectangleF(cx + i * slot, r.Y, slot, ch + labelH);
                bool hov = hitR.Contains(mouse);
                if (hov) hover = i;
                bool cur = Range == 1 ? (Day == DateTime.Today && i == DateTime.Now.Hour) : sum.BarDays[i] == DateTime.Today;
                Theme.Fill(g, Theme.A(Theme.Card2, 120), new RectangleF(bx, r.Y, bw, ch), Math.Min(S(4), bw / 2));
                if (bars[i] >= 1)
                {
                    float hh = Math.Max(bhh, S(3));
                    var br = new RectangleF(bx, r.Y + ch - hh, bw, hh);
                    Color c1 = hov || cur ? Theme.Accent2 : Color.FromArgb(150, 136, 255), c2 = Theme.Accent;
                    using (var lg = new LinearGradientBrush(new RectangleF(br.X, br.Y - 1, br.Width, br.Height + 2), c1, c2, LinearGradientMode.Vertical))
                    using (var p = Theme.Round(br, Math.Min(S(4), bw / 2))) g.FillPath(lg, p);
                }
                string lab = null;
                if (Range == 1) { if (i % 3 == 0) lab = i.ToString("00"); }
                else if (Range == 7) lab = sum.BarDays[i].ToString("ddd", TR);
                else if (i == 0 || i % 5 == 4 || (i == n - 1 && n % 5 >= 3)) lab = sum.BarDays[i].Day.ToString();
                if (lab != null) Center(g, lab, fTiny, cur ? Theme.Text : Theme.Muted, new RectangleF(cx + i * slot - S(20), r.Y + ch + S(3), slot + S(40), labelH));
                if (Range > 1 && sum.BarDays[i] <= DateTime.Today) { var d = sum.BarDays[i]; Hit(hitR, () => Go(1, d)); }
            }
            if (hover >= 0)
            {
                string tip = Range == 1
                    ? hover.ToString("00") + ":00 – " + ((hover + 1) % 24).ToString("00") + ":00   " + Theme.Fmt(bars[hover])
                    : sum.BarDays[hover].ToString("d MMMM dddd", TR) + (sum.BarDays[hover] > DateTime.Today ? "   henüz gelmedi" : "   " + Theme.Fmt(bars[hover]) + "   (detay için tıkla)");
                var sz = TextRenderer.MeasureText(tip, fSmall);
                float tw = sz.Width + S(20);
                float tx = Math.Min(Math.Max(cx, cx + hover * slot + slot / 2 - tw / 2), cx + cwid - tw);
                var tb = new RectangleF(tx, r.Y - S(8), tw, sz.Height + S(10));
                Theme.Fill(g, Color.FromArgb(48, 53, 66), tb, S(8));
                DrawText(g, tip, fSmall, Theme.Text, tb.X + S(10), tb.Y + S(5));
            }
        }

        void StatCard(Graphics g, RectangleF r, string label, string value, string sub, Color accent)
        {
            Theme.Fill(g, Theme.Card, r, S(16));
            Theme.Fill(g, accent, new RectangleF(r.X + S(16), r.Y + S(18), S(4), r.Height - S(36)), S(2));
            DrawText(g, label, fTiny, Theme.Muted, r.X + S(30), r.Y + S(14));
            DrawTextClip(g, value, fH, Theme.Text, new RectangleF(r.X + S(30), r.Y + S(33), r.Width - S(40), S(24)));
            if (sub.Length > 0) DrawText(g, sub, fTiny, Theme.Muted, r.X + S(30), r.Y + S(57));
        }

        void NavBtn(Graphics g, RectangleF r, string t, bool enabled, Action a)
        {
            Theme.Fill(g, enabled && r.Contains(mouse) ? Theme.Card2 : Theme.Card, r, S(10));
            Center(g, t, fTitle, enabled ? Theme.Text : Theme.Line, new RectangleF(r.X, r.Y - S(3), r.Width, r.Height));
            if (enabled) Hit(r, a);
        }

        void ToolBtn(Graphics g, RectangleF r, string t, Action a)
        {
            Theme.Fill(g, r.Contains(mouse) ? Theme.Card2 : Theme.Card, r, S(10));
            Center(g, t, fSmall, Theme.Text, r);
            Hit(r, a);
        }

        // Ekranda seçili dönemi (gün / hafta / ay) Excel dosyasına yazar
        void Export()
        {
            DateTime from = PeriodStart(), to = PeriodEnd();
            if (to > DateTime.Today) to = DateTime.Today;
            string span = from.ToString("yyyy-MM-dd") + (from == to ? "" : " - " + to.ToString("yyyy-MM-dd"));
            using (var d = new SaveFileDialog { Title = "Excel'e aktar", Filter = "Excel dosyası (*.xlsx)|*.xlsx", DefaultExt = "xlsx", FileName = "Ekran Süresi " + span + ".xlsx",
                InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments) })
            {
                if (d.ShowDialog(FindForm()) != DialogResult.OK) return;
                try
                {
                    tracker.Save(); // bugünün son hâli de dosyadan okunur
                    ExcelExport.Write(d.FileName, from, to, Store.Load, tracker.Vows.All);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(FindForm(), "Dosya kaydedilemedi. Dosya Excel'de açıksa kapatıp tekrar dene.\n\n" + ex.Message, "Ekran Süresi", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                try { Process.Start("explorer.exe", "/select,\"" + d.FileName + "\""); } catch { }
            }
        }

        void EditItem(Row r) { if (Dialogs.Show(() => new ItemDialog(r.Kind, r.Name))) Reload(); }

        // Satırın sağındaki ⋯: kategori ve limit penceresi
        void MoreBtn(Graphics g, Row r, float right, float cy, float h, RectangleF clip)
        {
            var b = new RectangleF(right - S(32), cy + (h - S(28)) / 2, S(28), S(28));
            bool hov = b.Contains(mouse) && clip.Contains(mouse);
            if (hov) Theme.Fill(g, Theme.Line, b, S(8));
            Color c = hov ? Theme.Text : Theme.Muted;
            for (int i = -1; i <= 1; i++) Theme.Fill(g, c, new RectangleF(b.X + b.Width / 2 + i * S(6) - S(1.5f), b.Y + b.Height / 2 - S(1.5f), S(3), S(3)), S(1.5f));
            var hit = RectangleF.Intersect(b, clip);
            if (hit.Width > 0 && hit.Height > 0) Hit(hit, () => EditItem(r));
        }

        void Hit(RectangleF r, Action a) { hits.Add(new KeyValuePair<RectangleF, Action>(r, a)); }

        const TextFormatFlags Base = TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        static void DrawText(Graphics g, string s, Font f, Color c, float x, float y)
        { TextRenderer.DrawText(g, s, f, new Point((int)x, (int)y), c, Base); }
        static void DrawTextClip(Graphics g, string s, Font f, Color c, RectangleF r)
        { TextRenderer.DrawText(g, s, f, Rectangle.Round(r), c, Base | TextFormatFlags.EndEllipsis); }
        static void Center(Graphics g, string s, Font f, Color c, RectangleF r)
        { TextRenderer.DrawText(g, s, f, Rectangle.Round(r), c, Base | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); }
        static void RightText(Graphics g, string s, Font f, Color c, RectangleF r)
        { TextRenderer.DrawText(g, s, f, Rectangle.Round(r), c, Base | TextFormatFlags.Right); }

        // --------------------------------------------------------------- etkileşim
        protected override void OnMouseMove(MouseEventArgs e)
        {
            mouse = e.Location;
            Cursor = hits.Any(h => h.Key.Contains(mouse)) ? Cursors.Hand : Cursors.Default;
            Invalidate();
        }
        protected override void OnMouseLeave(EventArgs e) { mouse = new Point(-1, -1); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus();
            if (e.Button != MouseButtons.Left) return;
            foreach (var h in hits.ToList()) if (h.Key.Contains(e.Location)) { h.Value(); return; }
        }
        protected override void OnMouseWheel(MouseEventArgs e)
        {
            scroll -= e.Delta * (int)S(58) / 120;
            scroll = Math.Max(0, Math.Min(scroll, Math.Max(0, contentH - listH)));
            Invalidate();
        }
        protected override bool IsInputKey(Keys key) { return key == Keys.Left || key == Keys.Right || key == Keys.Up || key == Keys.Down || base.IsInputKey(key); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Left) Go(Range, Shift(-1));
            else if (e.KeyCode == Keys.Right && (Range == 1 ? Day < DateTime.Today : CanNext)) Go(Range, Shift(1));
            else if (e.KeyCode == Keys.Home) Go(Range, DateTime.Today);
            else if (e.KeyCode == Keys.Down) { scroll += (int)S(58); Invalidate(); }
            else if (e.KeyCode == Keys.Up) { scroll = Math.Max(0, scroll - (int)S(58)); Invalidate(); }
            else if (e.KeyCode == Keys.D1) Go(1, Day);
            else if (e.KeyCode == Keys.D2) Go(7, Day);
            else if (e.KeyCode == Keys.D3) Go(30, Day);
        }
        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Tab) { Tab = (Tab + 1) % 4; scroll = 0; Invalidate(); return true; }
            return base.ProcessDialogKey(keyData);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (var b in icons.Values) if (b != null) b.Dispose();
                icons.Clear(); cache.Clear();
                foreach (var f in new[] { fTitle, fBig, fH, fBody, fSmall, fTiny }) if (f != null) f.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Ayarlar: hedef, mola, haftalık özet, limitler, kategoriler ve gösterilmiş uyarılar
    static class Settings
    {
        static readonly string FilePath = Path.Combine(SafeFile.Root, "ayarlar.txt");
        public static int GoalMinutes;      // 0 = hedef yok
        public static string Fired90 = "", Fired100 = "";   // "yyyy-MM-dd|hedef" biçiminde
        public static bool BreakOn = true, WeeklyOn = true;
        public static int BreakMinutes = 60;
        public static string WeekStamp = "";                // özeti gösterilen haftanın pazartesisi
        // Anahtar: "A|uygulama adı" ya da "S|site adı"
        public static readonly Dictionary<string, int> Limits = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        public static readonly Dictionary<string, string> Cats = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public static readonly HashSet<string> FiredLimits = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        public static string ItemKey(char kind, string name) { return kind + "|" + name; }

        public static void Load()
        {
            try
            {
                if (!File.Exists(FilePath)) return;
                foreach (var line in File.ReadAllLines(FilePath, Encoding.UTF8))
                {
                    int i = line.IndexOf('='); if (i < 0) continue;
                    string k = line.Substring(0, i).Trim(), v = line.Substring(i + 1).Trim();
                    var p = v.Split('\t'); int n;
                    if (k == "hedef_dk") int.TryParse(v, out GoalMinutes);
                    else if (k == "uyari90") Fired90 = v;
                    else if (k == "uyari100") Fired100 = v;
                    else if (k == "mola") BreakOn = v != "0";
                    else if (k == "mola_dk") { if (int.TryParse(v, out n) && n >= 10) BreakMinutes = n; }
                    else if (k == "haftalik") WeeklyOn = v != "0";
                    else if (k == "haftalik_son") WeekStamp = v;
                    else if (k == "limit") { if (p.Length == 2 && p[1].Length > 2 && int.TryParse(p[0], out n) && n > 0) Limits[p[1]] = n; }
                    else if (k == "kategori") { if (p.Length == 2 && p[1].Length > 2) Cats[p[1]] = p[0]; }
                    else if (k == "limit_uyari") FiredLimits.Add(v);
                }
            }
            catch { }
        }

        public static void Save()
        {
            try
            {
                var sb = new StringBuilder();
                Action<string, object> w = (k, v) => sb.Append(k).Append('=').Append(v).Append("\r\n");
                w("hedef_dk", GoalMinutes); w("uyari90", Fired90); w("uyari100", Fired100);
                w("mola", BreakOn ? 1 : 0); w("mola_dk", BreakMinutes); w("haftalik", WeeklyOn ? 1 : 0); w("haftalik_son", WeekStamp);
                foreach (var kv in Limits) w("limit", kv.Value + "\t" + kv.Key);
                foreach (var kv in Cats) w("kategori", kv.Value + "\t" + kv.Key);
                foreach (var f in FiredLimits) w("limit_uyari", f);
                SafeFile.Write(FilePath, sb.ToString());
            }
            catch { }
        }

        public static string Stamp() { return DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + "|" + GoalMinutes; }
    }

    static class Ui
    {
        public static Button Btn(string text, bool primary, float k)
        {
            var b = new Button { Text = text, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand, AutoSize = false,
                Font = new Font("Segoe UI Semibold", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel),
                BackColor = primary ? Theme.Accent : Theme.Card2, ForeColor = Theme.Text, Height = (int)(40 * k) };
            b.FlatAppearance.BorderSize = 0;
            b.FlatAppearance.MouseOverBackColor = primary ? Color.FromArgb(140, 126, 255) : Color.FromArgb(48, 53, 66);
            return b;
        }
        public static float Scale(Control c) { using (var g = c.CreateGraphics()) return g.DpiX / 96f; }
    }

    // Günlük hedef ayarlama penceresi
    class GoalSetDialog : Form
    {
        readonly NumericUpDown hours = new NumericUpDown(), mins = new NumericUpDown();

        public GoalSetDialog()
        {
            float k = Ui.Scale(this);
            Text = "Günlük ekran süresi hedefi";
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            BackColor = Theme.Bg; ForeColor = Theme.Text; AutoScaleMode = AutoScaleMode.None;
            ClientSize = new Size((int)(420 * k), (int)(250 * k));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            var fBody = new Font("Segoe UI", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            var fNum = new Font("Segoe UI Semibold", 20f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            var info = new Label { Text = "Bugünkü ekran süren bu hedefin %90'ına gelince bildirim,\n%100'üne gelince ekranın ortasında uyarı gösterilir.",
                Font = fBody, ForeColor = Theme.Muted, AutoSize = false, Location = new Point((int)(24 * k), (int)(18 * k)), Size = new Size((int)(380 * k), (int)(44 * k)) };
            int cur = Settings.GoalMinutes > 0 ? Settings.GoalMinutes : 600;
            foreach (var n in new[] { hours, mins })
            {
                n.Font = fNum; n.BackColor = Theme.Card2; n.ForeColor = Theme.Text; n.BorderStyle = BorderStyle.None;
                n.TextAlign = HorizontalAlignment.Center; n.Width = (int)(90 * k);
            }
            hours.Minimum = 0; hours.Maximum = 23; hours.Value = cur / 60;
            mins.Minimum = 0; mins.Maximum = 55; mins.Increment = 5; mins.Value = (cur % 60) / 5 * 5;
            hours.Location = new Point((int)(24 * k), (int)(80 * k));
            var lh = new Label { Text = "saat", Font = fBody, ForeColor = Theme.Muted, AutoSize = true, Location = new Point((int)(120 * k), (int)(90 * k)) };
            mins.Location = new Point((int)(180 * k), (int)(80 * k));
            var lm = new Label { Text = "dakika", Font = fBody, ForeColor = Theme.Muted, AutoSize = true, Location = new Point((int)(276 * k), (int)(90 * k)) };
            var save = Ui.Btn("Kaydet", true, k); save.Width = (int)(120 * k); save.Location = new Point((int)(276 * k), (int)(180 * k));
            var off = Ui.Btn("Hedefi kaldır", false, k); off.Width = (int)(130 * k); off.Location = new Point((int)(24 * k), (int)(180 * k));
            var cancel = Ui.Btn("İptal", false, k); cancel.Width = (int)(100 * k); cancel.Location = new Point((int)(166 * k), (int)(180 * k));
            save.Click += (s, e) =>
            {
                int v = (int)hours.Value * 60 + (int)mins.Value;
                Settings.GoalMinutes = Math.Max(0, v); Settings.Save();
                DialogResult = DialogResult.OK;
            };
            off.Click += (s, e) => { Settings.GoalMinutes = 0; Settings.Save(); DialogResult = DialogResult.OK; };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            off.Visible = Settings.GoalMinutes > 0;
            AcceptButton = save; CancelButton = cancel;
            Controls.AddRange(new Control[] { info, hours, lh, mins, lm, save, off, cancel });
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(Handle); }

        static GoalSetDialog open;
        public static bool ShowOnce()
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return false; }
            using (open = new GoalSetDialog()) { var r = open.ShowDialog(); open = null; return r == DialogResult.OK; }
        }
    }

    // %100'de ekranın ortasında çıkan uyarı. İki seçenek de yalnızca pencereyi kapatır; bilgisayara dokunulmaz.
    class GoalReachedDialog : Form
    {
        readonly float k;
        readonly string line1, line2;

        public GoalReachedDialog(double totalSec, Action<bool> chosen)
        {
            k = Ui.Scale(this);
            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = true; TopMost = true;
            Text = "Ekran süreni doldurdun";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Card; DoubleBuffered = true;
            ClientSize = new Size((int)(540 * k), (int)(250 * k));
            var wa = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            line1 = "Günlük ekran süreni doldurdun";
            line2 = "Bugün " + Theme.Fmt(totalSec) + " ekran başındasın (hedefin " + Theme.Fmt(Settings.GoalMinutes * 60) + ").\nÇalışmaya devam etmek mi istiyorsun, yoksa bilgisayarı kapatacak mısın?";
            var go = Ui.Btn("Çalışmaya devam et", true, k); go.Size = new Size((int)(210 * k), (int)(44 * k));
            var stop = Ui.Btn("Bilgisayarı kapatacağım", false, k); stop.Size = new Size((int)(210 * k), (int)(44 * k));
            stop.Location = new Point((int)(28 * k), ClientSize.Height - (int)(72 * k));
            go.Location = new Point(ClientSize.Width - (int)(28 * k) - go.Width, ClientSize.Height - (int)(72 * k));
            // Seçim yalnızca söz istatistiğine yazılır; bilgisayar hiçbir durumda KAPATILMAZ
            go.Click += (s, e) => { chosen(false); Close(); };
            stop.Click += (s, e) => { chosen(true); Close(); };
            Controls.Add(go); Controls.Add(stop);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var pen = new Pen(Theme.Accent, Math.Max(1f, 2 * k))) g.DrawRectangle(pen, 1, 1, ClientSize.Width - 2, ClientSize.Height - 2);
            Theme.Fill(g, Theme.A(Theme.Accent, 50), new RectangleF(28 * k, 28 * k, 44 * k, 44 * k), 12 * k);
            using (var f = new Font("Segoe UI Semibold", 22f * k, FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, "⏰", f, new Rectangle((int)(28 * k), (int)(28 * k), (int)(44 * k), (int)(44 * k)), Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            using (var f = new Font("Segoe UI Semibold", 20f * k, FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, line1, f, new Point((int)(88 * k), (int)(34 * k)), Theme.Text, TextFormatFlags.NoPrefix);
            using (var f = new Font("Segoe UI", 14f * k, FontStyle.Regular, GraphicsUnit.Pixel))
                TextRenderer.DrawText(g, line2, f, new Rectangle((int)(28 * k), (int)(92 * k), ClientSize.Width - (int)(56 * k), (int)(70 * k)), Theme.Muted, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        }

        // Odağı çalma: o sırada yazı yazılıyorsa Enter / boşluk yanlışlıkla seçim yapmasın
        protected override bool ShowWithoutActivation { get { return true; } }
    }

    class Panelim : Form
    {
        readonly Dashboard dash;
        readonly System.Windows.Forms.Timer refresh = new System.Windows.Forms.Timer();

        public Panelim(Tracker t)
        {
            float scale;
            using (var g = CreateGraphics()) scale = g.DpiX / 96f;
            Text = "Ekran Süresi";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            AutoScaleMode = AutoScaleMode.None;
            // Son kapatıldığı konum ve boyutla açılır (ilk seferde 1. ekranın ortasında)
            StartPosition = FormStartPosition.Manual;
            BackColor = Theme.Bg;
            var wa = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size((int)Math.Min(900 * scale, wa.Width * 0.9), (int)Math.Min(920 * scale, wa.Height * 0.92));
            Location = new Point(wa.X + (wa.Width - Width) / 2, wa.Y + (wa.Height - Height) / 2);
            LoadPlacement();
            MinimumSize = new Size((int)(660 * scale), (int)(640 * scale));
            KeyPreview = true;
            dash = new Dashboard(t, scale) { Dock = DockStyle.Fill };
            Controls.Add(dash);
            refresh.Interval = 2000;
            refresh.Tick += (s, e) => { if (WindowState != FormWindowState.Minimized && dash.Day >= DateTime.Today.AddDays(-1)) dash.Reload(); };
            refresh.Start();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(Handle); }

        static readonly string PlacementFile = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EkranSuresi", "pencere.txt");
        public bool WasMaximized;

        void LoadPlacement()
        {
            try
            {
                if (!File.Exists(PlacementFile)) return;
                var p = File.ReadAllText(PlacementFile).Trim().Split(',');
                if (p.Length < 5) return;
                var r = new Rectangle(int.Parse(p[0]), int.Parse(p[1]), int.Parse(p[2]), int.Parse(p[3]));
                // pencere hâlâ bağlı bir ekranda görünüyorsa kullan (ekran çıkarıldıysa varsayılana dön)
                bool visible = Screen.AllScreens.Any(sc => { var i = Rectangle.Intersect(sc.WorkingArea, r); return i.Width >= 200 && i.Height >= 150; });
                if (!visible || r.Width < 300 || r.Height < 300) return;
                Bounds = r;
                WasMaximized = p[4] == "1";
                if (WasMaximized) WindowState = FormWindowState.Maximized;
            }
            catch { }
        }

        void SavePlacement()
        {
            try
            {
                var r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                bool max = WindowState == FormWindowState.Maximized || (WindowState == FormWindowState.Minimized && WasMaximized);
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(PlacementFile));
                File.WriteAllText(PlacementFile, r.X + "," + r.Y + "," + r.Width + "," + r.Height + "," + (max ? "1" : "0"));
            }
            catch { }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (WindowState != FormWindowState.Minimized) WasMaximized = WindowState == FormWindowState.Maximized;
        }

        protected override void OnFormClosing(FormClosingEventArgs e) { SavePlacement(); base.OnFormClosing(e); }
        protected override void OnShown(EventArgs e) { base.OnShown(e); dash.Focus(); }
        public void RefreshNow() { dash.Reload(); }
        public void ShowPeriod(int range, DateTime day) { dash.Go(range, day); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Escape) Close(); else base.OnKeyDown(e); }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { refresh.Stop(); refresh.Dispose(); }
            base.Dispose(disposing);
        }
    }

    class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string RunName = "EkranSuresi";
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Tracker tracker = InitTracker();
        static Tracker InitTracker() { Settings.Load(); return new Tracker(); }
        readonly System.Windows.Forms.Timer tick = new System.Windows.Forms.Timer();
        readonly Control invoker = new Control();
        readonly ToolStripMenuItem miAuto;
        Panelim panel;

        public TrayApp(bool showPanel, EventWaitHandle showEvent)
        {
            invoker.CreateControl();
            var h = invoker.Handle; // tutamacı oluştur

            var menu = new ContextMenuStrip();
            menu.Items.Add("Paneli aç", null, (s, e) => ShowPanel());
            miAuto = new ToolStripMenuItem("Windows açılınca başlat", null, (s, e) => ToggleAuto());
            miAuto.Checked = IsAuto();
            menu.Items.Add(miAuto);
            menu.Items.Add("Günlük hedef...", null, (s, e) => { if (GoalSetDialog.ShowOnce() && panel != null && !panel.IsDisposed) panel.RefreshNow(); });
            menu.Items.Add("Ayarlar...", null, (s, e) => { if (Dialogs.Show(() => new SettingsDialog()) && panel != null && !panel.IsDisposed) panel.RefreshNow(); });
            menu.Items.Add("Veri klasörünü aç", null, (s, e) => { Directory.CreateDirectory(Store.Dir); Process.Start("explorer.exe", Store.Dir); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Çıkış (takibi durdur)", null, (s, e) => ExitApp());

            try { tray.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { tray.Icon = SystemIcons.Application; }
            tray.Text = "Ekran Süresi";
            tray.ContextMenuStrip = menu;
            tray.Visible = true;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };

            tick.Interval = 1000;
            tick.Tick += (s, e) => { try { tracker.Tick(); } catch { } };
            tick.Tick += (s, e) => PumpNotices();
            tracker.GoalReached += OnGoal;
            tracker.Notice += Notify;
            tray.BalloonTipClicked += (s, e) =>
            {
                ShowPanel();
                if (shownKind == "hafta") panel.ShowPeriod(7, DateTime.Today.AddDays(-7));
            };
            tick.Start();

            SystemEvents.SessionEnding += (s, e) => { if (e.Reason == SessionEndReasons.SystemShutdown) tracker.Vows.ShuttingDown(DateTime.Now); tracker.Save(); };
            SystemEvents.PowerModeChanged += (s, e) => { if (e.Mode == PowerModes.Suspend) { tracker.Vows.Slept(DateTime.Now); tracker.Save(); } };
            Application.ApplicationExit += (s, e) => tracker.Shutdown();

            var listen = new Thread(() =>
            {
                while (true)
                {
                    showEvent.WaitOne();
                    try { invoker.BeginInvoke((Action)ShowPanel); } catch { }
                }
            });
            listen.IsBackground = true; listen.Start();

            if (showPanel) ShowPanel();
            else
            {
                var once = new System.Windows.Forms.Timer { Interval = 5000 };
                once.Tick += (s, e) => { once.Stop(); once.Dispose(); Native.TrimMemory(); };
                once.Start();
            }
        }

        // Aynı anda gelen bildirimler birbirini silmesin diye sırayla gösterilir
        readonly Queue<string[]> notices = new Queue<string[]>();
        DateTime lastNotice = DateTime.MinValue;
        string shownKind = "";

        void Notify(string kind, string title, string text)
        {
            notices.Enqueue(new[] { kind, title, text });
            PumpNotices();
        }

        void PumpNotices()
        {
            if (notices.Count == 0 || Math.Abs((DateTime.Now - lastNotice).TotalSeconds) < 8) return;
            var n = notices.Dequeue();
            lastNotice = DateTime.Now; shownKind = n[0];
            string text = n[2].Length > 250 ? n[2].Substring(0, 249) + "…" : n[2]; // Windows sınırı 255 karakter
            tray.ShowBalloonTip(15000, n[1], text, ToolTipIcon.Info);
        }

        GoalReachedDialog goalDlg;
        void OnGoal(int pct, double total)
        {
            if (pct == 90)
            {
                Notify("hedef", "Ekran süresi: %90",
                    "Günlük ekran süresi hedefinin %90'ını doldurdun (" + Theme.Fmt(total) + " / " + Theme.Fmt(Settings.GoalMinutes * 60) + ").");
                return;
            }
            if (goalDlg != null && !goalDlg.IsDisposed) { goalDlg.Activate(); return; }
            goalDlg = new GoalReachedDialog(total, stop =>
            {
                tracker.Vows.Add(stop, DateTime.Now);
                if (panel != null && !panel.IsDisposed) panel.RefreshNow();
            });
            goalDlg.FormClosed += (s, e) => { goalDlg = null; };
            goalDlg.Show();
        }

        void ShowPanel()
        {
            if (panel == null || panel.IsDisposed)
            {
                panel = new Panelim(tracker);
                panel.FormClosed += (s, e) =>
                {
                    panel = null;
                    // Panel kapanınca belleği geri ver: arka planda sadece küçük takipçi kalır
                    var t = new System.Windows.Forms.Timer { Interval = 300 };
                    t.Tick += (s2, e2) => { t.Stop(); t.Dispose(); Native.TrimMemory(); };
                    t.Start();
                };
                panel.Show();
            }
            if (panel.WindowState == FormWindowState.Minimized) panel.WindowState = panel.WasMaximized ? FormWindowState.Maximized : FormWindowState.Normal;
            panel.Activate(); panel.BringToFront();
        }

        static bool IsAuto()
        {
            try { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue(RunName) != null; }
            catch { return false; }
        }

        void ToggleAuto()
        {
            try
            {
                using (var k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (IsAuto()) k.DeleteValue(RunName, false);
                    else k.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --tray");
                }
            }
            catch { }
            miAuto.Checked = IsAuto();
        }

        void ExitApp()
        {
            tick.Stop();
            tracker.Shutdown();
            tray.Visible = false;
            if (panel != null && !panel.IsDisposed) panel.Close();
            ExitThread();
        }
    }

    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            using (var mutex = new Mutex(true, "EkranSuresi_Tekil_v1", out created))
            {
                var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, "EkranSuresi_Goster_v1");
                if (!created)
                {
                    showEvent.Set(); // zaten çalışıyor: paneli açtır
                    return;
                }
                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                bool trayOnly = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
                Application.Run(new TrayApp(!trayOnly, showEvent));
                GC.KeepAlive(mutex);
            }
        }
    }
}
