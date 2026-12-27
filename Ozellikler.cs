// Ekran Süresi v3 - söz takibi, limitler, kategoriler, haftalık özet, Excel'e aktarma ve ayar pencereleri
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace EkranSuresi
{
    static class SafeFile
    {
        public static readonly string Root = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EkranSuresi");

        // Yarım yazılmış dosya kalmasın diye önce geçici dosyaya yazar
        public static void Write(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
        }
    }

    // ------------------------------------------------------------------ Söz takibi

    enum PromiseState { Pending, Kept, Broken, Unknown }

    class Promise
    {
        public DateTime At;          // düğmeye basılan an
        public bool Stop;            // true: "Bilgisayarı kapatacağım", false: "Çalışmaya devam et"
        public PromiseState State;
        public DateTime? Off;        // Windows kapanmaya başladı (henüz kesinleşmedi)
        public DateTime Seen;        // programın çalıştığı son an
        public DateTime Deadline { get { return At.AddMinutes(Promises.WindowMinutes); } }
    }

    // %100 penceresindeki seçim 10 dakika sonra değerlendirilir:
    //   "Kapatacağım": bu sürede bilgisayar kapandı / uykuya geçti -> tutuldu
    //   "Devam et"   : bu sürede bilgisayar açık kaldı             -> tutuldu
    class Promises
    {
        public const int WindowMinutes = 10;
        public readonly List<Promise> All = new List<Promise>();
        readonly string file;
        int sinceSave;

        public Promises(string path) { file = path; }

        static string T(DateTime d) { return d.ToString("s", CultureInfo.InvariantCulture); }
        static DateTime? P(string s)
        {
            DateTime d;
            return DateTime.TryParseExact(s, "s", CultureInfo.InvariantCulture, DateTimeStyles.None, out d) ? d : (DateTime?)null;
        }

        // Açılışta çağrılır. boot: bilgisayarın açıldığı an
        public void Load(DateTime now, DateTime boot)
        {
            try
            {
                if (File.Exists(file))
                    foreach (var line in File.ReadAllLines(file, Encoding.UTF8))
                    {
                        var p = line.Split('\t');
                        if (p.Length < 5) continue;
                        var at = P(p[0]); PromiseState st;
                        if (at == null || !Enum.TryParse(p[2], out st)) continue;
                        All.Add(new Promise { At = at.Value, Stop = p[1] == "kapat", State = st, Off = P(p[3]), Seen = P(p[4]) ?? at.Value });
                    }
            }
            catch { }

            bool changed = false;
            foreach (var x in Pending())
            {
                changed = true;
                if (x.Off != null) Resolve(x, x.Off.Value <= x.Deadline);          // Windows düzgün kapatılmıştı
                else if (boot > x.At) Resolve(x, x.Seen <= x.Deadline);            // elektrik kesintisi / zorla kapatma
                else if (now >= x.Deadline) x.State = PromiseState.Unknown;        // program o sırada kapalıydı, bilinemez
            }
            if (changed) Save();
        }

        List<Promise> Pending() { return All.Where(x => x.State == PromiseState.Pending).ToList(); }

        static void Resolve(Promise x, bool wentOff)
        {
            x.State = x.Stop == wentOff ? PromiseState.Kept : PromiseState.Broken;
            x.Off = null;
        }

        public void Add(bool stop, DateTime now)
        {
            now = new DateTime(now.Year, now.Month, now.Day, now.Hour, now.Minute, now.Second);
            All.Add(new Promise { At = now, Stop = stop, Seen = now });
            Save();
        }

        // Windows kapanıyor. Kapanma iptal edilebileceği için kesin sonuç bir sonraki açılışta verilir.
        public void ShuttingDown(DateTime now)
        {
            foreach (var x in Pending()) x.Off = now;
            Save();
        }

        // Bilgisayar "when" anında uykuya geçti
        public void Slept(DateTime when)
        {
            var list = Pending(); if (list.Count == 0) return;
            foreach (var x in list) Resolve(x, when <= x.Deadline);
            Save();
        }

        public void Tick(DateTime now)
        {
            var list = Pending(); if (list.Count == 0) return;
            bool changed = false;
            foreach (var x in list)
            {
                if (x.Off != null && now > x.Off.Value.AddSeconds(60)) { x.Off = null; changed = true; } // kapanma iptal edilmiş
                if (x.Off == null && now >= x.Deadline) { Resolve(x, false); changed = true; }
                x.Seen = now;
            }
            if (changed || ++sinceSave >= 20) { sinceSave = 0; Save(); }
        }

        void Save()
        {
            try
            {
                var sb = new StringBuilder();
                foreach (var x in All)
                    sb.Append(T(x.At)).Append('\t').Append(x.Stop ? "kapat" : "devam").Append('\t').Append(x.State).Append('\t')
                      .Append(x.Off == null ? "-" : T(x.Off.Value)).Append('\t').Append(T(x.Seen)).Append('\n');
                SafeFile.Write(file, sb.ToString());
            }
            catch { }
        }

        public static string Label(bool stop) { return stop ? "Bilgisayarı kapatacağım" : "Çalışmaya devam et"; }
        public static string Label(PromiseState s)
        {
            return s == PromiseState.Kept ? "Tutuldu" : s == PromiseState.Broken ? "Tutulmadı" : s == PromiseState.Pending ? "Bekliyor" : "Bilinmiyor";
        }
    }

    // ------------------------------------------------------------------ Kategoriler

    static class Categories
    {
        public const string Work = "İş", Fun = "Eğlence", Talk = "İletişim", Other = "Diğer";

        static readonly string[] WorkWords = { "visual studio", "code", "cursor", "codex", "claude", "chatgpt", "openai", "gemini", "github", "gitlab", "bionluk",
            "tradingview", "metatrader", "binance", "android studio", "studio64", "postman", "eclipse", "intellij", "idea64", "arduino", "antigravity", "docker",
            "word", "excel", "powerpoint", "terminal", "powershell", "figma", "notion", "supabase", "vercel", "stack overflow", "linkedin", "upwork", "fiverr",
            "localhost", "unity", "unity editor", "notepad", "not defteri" };
        static readonly string[] FunWords = { "youtube", "netflix", "hbo max", "hbomax", "twitch", "spotify", "disney", "disneyplus", "prime video", "primevideo", "steam",
            "epic games", "epicgameslauncher", "vlc", "kick", "tabii", "exxen", "gain", "mubi", "puhutv", "blutv", "instagram", "tiktok", "reddit", "facebook", "x", "okey101", "dailymotion", "vimeo" };
        static readonly string[] TalkWords = { "whatsapp", "discord", "telegram", "slack", "teams", "zoom", "outlook", "gmail", "messenger", "skype", "signal", "thunderbird", "google meet" };

        static bool Has(string norm, string[] words) { return words.Any(w => norm.Contains(" " + w + " ")); }

        public static string Guess(string name)
        {
            var sb = new StringBuilder(" ");
            foreach (char c in (name ?? "").ToLowerInvariant()) sb.Append(char.IsLetterOrDigit(c) ? c : ' ');
            string n = sb.Append(' ').ToString();
            while (n.Contains("  ")) n = n.Replace("  ", " ");
            if (Has(n, TalkWords)) return Talk;
            if (Has(n, FunWords)) return Fun;
            if (Has(n, WorkWords)) return Work;
            return Other;
        }

        // kind: 'A' uygulama, 'S' site
        public static string Of(char kind, string name)
        {
            string c;
            return Settings.Cats.TryGetValue(Settings.ItemKey(kind, name), out c) ? c : Guess(name);
        }

        public static Color ColorOf(string cat)
        {
            return cat == Work ? Theme.Accent : cat == Fun ? Color.FromArgb(244, 114, 182) : cat == Talk ? Theme.Green
                : cat == Other ? Theme.Muted : Theme.For(cat);
        }

        public static List<string> Known()
        {
            var l = new List<string> { Work, Fun, Talk, Other };
            foreach (var c in Settings.Cats.Values) if (!l.Contains(c, StringComparer.OrdinalIgnoreCase)) l.Add(c);
            return l;
        }
    }

    // ------------------------------------------------------------------ Günlük toplamlar

    static class Agg
    {
        public static string AppName(DayData dd, string exe)
        {
            if (exe.Equals("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase)) return "Windows uygulamaları";
            string n;
            if (!dd.Names.TryGetValue(exe, out n) || string.IsNullOrEmpty(n)) n = Path.GetFileNameWithoutExtension(exe);
            return Tracker.CleanName(n);
        }

        public static string SiteName(string key) { string n, d; SiteParse.Display(key, out n, out d); return n; }

        public static double Of(DayData dd, char kind, string name)
        {
            double t = 0;
            if (kind == 'A') { foreach (var kv in dd.Apps) if (AppName(dd, kv.Key).Equals(name, StringComparison.OrdinalIgnoreCase)) t += kv.Value; }
            else foreach (var kv in dd.Sites) if (SiteName(kv.Key).Equals(name, StringComparison.OrdinalIgnoreCase)) t += kv.Value;
            return t;
        }

        // Dünden geriye doğru, hedefin aşılmadığı gün sayısı. Bilgisayarın hiç açılmadığı günler seriyi bozmaz.
        public static int Streak(DayData today, DateTime day, Func<DateTime, DayData> load)
        {
            if (Settings.GoalMinutes > 0 && today.Total > Settings.GoalMinutes * 60.0) return 0;
            int n = 0, empty = 0;
            for (int i = 1; i <= 730 && empty < 30; i++)
            {
                var dd = load(day.AddDays(-i));
                double t = dd.Total;
                if (t < 60) { empty++; continue; }
                empty = 0;
                if (dd.Goal <= 0 || t > dd.Goal * 60.0) break;
                n++;
            }
            return n;
        }

        public static DateTime Monday(DateTime d) { return d.Date.AddDays(-(((int)d.DayOfWeek + 6) % 7)); }

        // Geçen haftanın özeti; veri yoksa null
        public static string WeekSummary(DateTime monday)
        {
            double total = 0;
            var apps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < 7; i++)
            {
                var dd = Store.Load(monday.AddDays(i));
                total += dd.Total;
                foreach (var kv in dd.Apps) { string n = AppName(dd, kv.Key); double c; apps.TryGetValue(n, out c); apps[n] = c + kv.Value; }
            }
            if (total < 60) return null;
            string s = "Toplam " + Theme.Fmt(total) + ", günde ortalama " + Theme.Fmt(total / 7) + ".\nEn çok: "
                + string.Join(", ", apps.OrderByDescending(a => a.Value).Take(3).Select(a => a.Key + " " + Theme.Fmt(a.Value)));
            return s;
        }
    }

    // ------------------------------------------------------------------ Excel'e aktarma

    static class ExcelExport
    {
        const int Head = 1, Date = 2, Dur = 3, Stamp = 4;

        class Sheet
        {
            public string Name; public string[] Cols; public int[] Widths;
            public List<object[]> Rows = new List<object[]>();
        }
        struct Styled { public double V; public int S; }

        static Styled D(DateTime d) { return new Styled { V = d.Date.ToOADate(), S = Date }; }
        static Styled Ts(DateTime d) { return new Styled { V = d.ToOADate(), S = Stamp }; }
        static Styled Sec(double s) { return new Styled { V = Math.Round(s) / 86400.0, S = Dur }; }

        public static void Write(string path, DateTime from, DateTime to, Func<DateTime, DayData> load, IEnumerable<Promise> promises)
        {
            var days = new Sheet { Name = "Günler", Cols = new[] { "Tarih", "Toplam süre", "Hedef", "Hedef durumu" }, Widths = new[] { 13, 14, 12, 16 } };
            var apps = new Sheet { Name = "Uygulamalar", Cols = new[] { "Tarih", "Uygulama", "Kategori", "Aktif süre", "2. ekranda açık" }, Widths = new[] { 13, 34, 14, 13, 16 } };
            var sites = new Sheet { Name = "Siteler", Cols = new[] { "Tarih", "Site", "Kategori", "Süre" }, Widths = new[] { 13, 34, 14, 13 } };
            var det = new Sheet { Name = "İçerikler", Cols = new[] { "Tarih", "Site", "İçerik / kanal", "Süre" }, Widths = new[] { 13, 22, 60, 13 } };
            var prom = new Sheet { Name = "Sözler", Cols = new[] { "Zaman", "Seçim", "Sonuç" }, Widths = new[] { 18, 28, 14 } };

            for (var d = from; d <= to; d = d.AddDays(1))
            {
                var dd = load(d);
                double total = dd.Total;
                if (total < 1 && dd.Side.Count == 0) continue;
                days.Rows.Add(new object[] { D(d), Sec(total), dd.Goal > 0 ? (object)Sec(dd.Goal * 60) : "", dd.Goal > 0 ? (total > dd.Goal * 60.0 ? "Aşıldı" : "Aşılmadı") : "Hedef yok" });

                var a = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in dd.Apps) Slot(a, Agg.AppName(dd, kv.Key))[0] += kv.Value;
                foreach (var kv in dd.Side) Slot(a, Agg.AppName(dd, kv.Key))[1] += kv.Value;
                foreach (var kv in a.OrderByDescending(x => x.Value[0]))
                    apps.Rows.Add(new object[] { D(d), kv.Key, Categories.Of('A', kv.Key), Sec(kv.Value[0]), Sec(kv.Value[1]) });

                var s = new Dictionary<string, double[]>(StringComparer.OrdinalIgnoreCase);
                foreach (var kv in dd.Sites) Slot(s, Agg.SiteName(kv.Key))[0] += kv.Value;
                foreach (var kv in s.OrderByDescending(x => x.Value[0]))
                    sites.Rows.Add(new object[] { D(d), kv.Key, Categories.Of('S', kv.Key), Sec(kv.Value[0]) });

                foreach (var kv in dd.Details.OrderByDescending(x => x.Value))
                {
                    int x = kv.Key.IndexOf('\u001f'); if (x < 0) continue;
                    det.Rows.Add(new object[] { D(d), Agg.SiteName(kv.Key.Substring(0, x)), kv.Key.Substring(x + 1), Sec(kv.Value) });
                }
            }
            foreach (var p in promises.Where(p => p.At.Date >= from && p.At.Date <= to))
                prom.Rows.Add(new object[] { Ts(p.At), Promises.Label(p.Stop), Promises.Label(p.State) });

            string tmp = path + ".tmp";
            using (var fs = new FileStream(tmp, FileMode.Create))
                Zip(fs, new[] { days, apps, sites, det, prom });
            if (File.Exists(path)) File.Delete(path);
            File.Move(tmp, path);
        }

        static double[] Slot(Dictionary<string, double[]> d, string k)
        {
            double[] v; if (!d.TryGetValue(k, out v)) d[k] = v = new double[2];
            return v;
        }

        static string X(string s)
        {
            var sb = new StringBuilder();
            s = s ?? "";
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsHighSurrogate(c) && i + 1 < s.Length && char.IsLowSurrogate(s[i + 1])) { sb.Append(c).Append(s[++i]); continue; }
                if (char.IsSurrogate(c) || c < ' ' || c >= '\uFFFE') continue;
                if (c == '&') sb.Append("&amp;"); else if (c == '<') sb.Append("&lt;"); else if (c == '>') sb.Append("&gt;"); else if (c == '"') sb.Append("&quot;");
                else sb.Append(c);
            }
            return sb.ToString();
        }

        static void Zip(Stream fs, Sheet[] sheets)
        {
            const string H = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>\n";
            const string M = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
            const string R = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
            const string P = "http://schemas.openxmlformats.org/package/2006/";
            const string CT = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
            using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
            {
                var types = new StringBuilder(H + "<Types xmlns=\"" + P + "content-types\"><Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                    + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"" + CT + "sheet.main+xml\"/><Override PartName=\"/xl/styles.xml\" ContentType=\"" + CT + "styles+xml\"/>");
                var wb = new StringBuilder(H + "<workbook xmlns=\"" + M + "\" xmlns:r=\"" + R + "\"><sheets>");
                var rels = new StringBuilder(H + "<Relationships xmlns=\"" + P + "relationships\">");
                for (int i = 0; i < sheets.Length; i++)
                {
                    int n = i + 1;
                    types.Append("<Override PartName=\"/xl/worksheets/sheet" + n + ".xml\" ContentType=\"" + CT + "worksheet+xml\"/>");
                    wb.Append("<sheet name=\"" + X(sheets[i].Name) + "\" sheetId=\"" + n + "\" r:id=\"rId" + n + "\"/>");
                    rels.Append("<Relationship Id=\"rId" + n + "\" Type=\"" + R + "/worksheet\" Target=\"worksheets/sheet" + n + ".xml\"/>");
                    Put(z, "xl/worksheets/sheet" + n + ".xml", H + SheetXml(sheets[i], M));
                }
                rels.Append("<Relationship Id=\"rId99\" Type=\"" + R + "/styles\" Target=\"styles.xml\"/></Relationships>");
                Put(z, "[Content_Types].xml", types + "</Types>");
                Put(z, "_rels/.rels", H + "<Relationships xmlns=\"" + P + "relationships\"><Relationship Id=\"rId1\" Type=\"" + R + "/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                Put(z, "xl/workbook.xml", wb + "</sheets></workbook>");
                Put(z, "xl/_rels/workbook.xml.rels", rels.ToString());
                Put(z, "xl/styles.xml", H + "<styleSheet xmlns=\"" + M + "\"><numFmts count=\"3\"><numFmt numFmtId=\"164\" formatCode=\"dd\\.mm\\.yyyy\"/><numFmt numFmtId=\"165\" formatCode=\"[h]:mm:ss\"/><numFmt numFmtId=\"166\" formatCode=\"dd\\.mm\\.yyyy\\ hh:mm\"/></numFmts>"
                    + "<fonts count=\"2\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font><font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font></fonts>"
                    + "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill><fill><patternFill patternType=\"gray125\"/></fill><fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF5B4BD6\"/></patternFill></fill></fills>"
                    + "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders><cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>"
                    + "<cellXfs count=\"5\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/><xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>"
                    + "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"165\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/><xf numFmtId=\"166\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/></cellXfs></styleSheet>");
            }
        }

        static string SheetXml(Sheet s, string ns)
        {
            var sb = new StringBuilder("<worksheet xmlns=\"" + ns + "\"><sheetViews><sheetView workbookViewId=\"0\"><pane ySplit=\"1\" topLeftCell=\"A2\" activePane=\"bottomLeft\" state=\"frozen\"/></sheetView></sheetViews><cols>");
            for (int i = 0; i < s.Widths.Length; i++) sb.Append("<col min=\"" + (i + 1) + "\" max=\"" + (i + 1) + "\" width=\"" + s.Widths[i] + "\" customWidth=\"1\"/>");
            sb.Append("</cols><sheetData>");
            Line(sb, 1, s.Cols, Head);
            for (int i = 0; i < s.Rows.Count; i++) Line(sb, i + 2, s.Rows[i], 0);
            sb.Append("</sheetData><autoFilter ref=\"A1:" + (char)('A' + s.Cols.Length - 1) + (s.Rows.Count + 1) + "\"/></worksheet>");
            return sb.ToString();
        }

        static void Line(StringBuilder sb, int row, object[] cells, int style)
        {
            sb.Append("<row r=\"" + row + "\">");
            for (int i = 0; i < cells.Length; i++)
            {
                string r = (char)('A' + i) + row.ToString(CultureInfo.InvariantCulture);
                if (cells[i] is Styled) { var v = (Styled)cells[i]; sb.Append("<c r=\"" + r + "\" s=\"" + v.S + "\"><v>" + v.V.ToString("R", CultureInfo.InvariantCulture) + "</v></c>"); }
                else sb.Append("<c r=\"" + r + "\" s=\"" + style + "\" t=\"inlineStr\"><is><t xml:space=\"preserve\">" + X((string)cells[i]) + "</t></is></c>");
            }
            sb.Append("</row>");
        }

        static void Put(ZipArchive z, string name, string text)
        {
            using (var s = z.CreateEntry(name).Open()) { var b = new UTF8Encoding(false).GetBytes(text); s.Write(b, 0, b.Length); }
        }
    }

    // ------------------------------------------------------------------ Pencereler

    // Ortak koyu tema pencere
    class DarkDialog : Form
    {
        protected readonly float k;
        protected readonly Font fBody, fHead, fNum;

        public DarkDialog(string title, int w, int h)
        {
            k = Ui.Scale(this);
            fBody = new Font("Segoe UI", 13f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fHead = new Font("Segoe UI Semibold", 14f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            fNum = new Font("Segoe UI Semibold", 16f * k, FontStyle.Regular, GraphicsUnit.Pixel);
            Text = title; AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = false; MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen; TopMost = true;
            BackColor = Theme.Bg; ForeColor = Theme.Text; Font = fBody;
            ClientSize = new Size(S(w), S(h));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
        }

        protected int S(float v) { return (int)(v * k); }

        protected Label Lbl(string t, int x, int y, int w, int h, bool head)
        {
            var l = new Label { Text = t, Font = head ? fHead : fBody, ForeColor = head ? Theme.Text : Theme.Muted, UseMnemonic = false,
                AutoSize = false, Location = new Point(S(x), S(y)), Size = new Size(S(w), S(h)) };
            Controls.Add(l); return l;
        }

        protected NumericUpDown Num(int x, int y, int min, int max, int step, int val)
        {
            var n = new NumericUpDown { Font = fNum, BackColor = Theme.Card2, ForeColor = Theme.Text, BorderStyle = BorderStyle.FixedSingle, TextAlign = HorizontalAlignment.Center,
                Minimum = min, Maximum = max, Increment = step, Value = Math.Max(min, Math.Min(max, val)), Location = new Point(S(x), S(y)), Width = S(74) };
            Controls.Add(n); return n;
        }

        protected CheckBox Chk(string t, int x, int y, int w, bool on)
        {
            var c = new CheckBox { Text = t, Checked = on, Font = fHead, ForeColor = Theme.Text, AutoSize = false, Location = new Point(S(x), S(y)), Size = new Size(S(w), S(26)) };
            Controls.Add(c); return c;
        }

        protected Button Btn(string t, bool primary, int x, int y, int w)
        {
            var b = Ui.Btn(t, primary, k); b.Location = new Point(S(x), S(y)); b.Width = S(w);
            Controls.Add(b); return b;
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Native.DarkTitleBar(Handle); }
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (disposing) { fBody.Dispose(); fHead.Dispose(); fNum.Dispose(); }
        }
    }

    // Tek bir uygulama ya da sitenin kategorisi ve günlük limiti
    class ItemDialog : DarkDialog
    {
        public ItemDialog(char kind, string name) : base(name, 400, 268)
        {
            string key = Settings.ItemKey(kind, name);
            Lbl("Kategori", 24, 18, 352, 20, true);
            var cat = new ComboBox { DropDownStyle = ComboBoxStyle.DropDown, FlatStyle = FlatStyle.Flat, Font = fNum, BackColor = Theme.Card2, ForeColor = Theme.Text,
                Location = new Point(S(24), S(42)), Width = S(352), MaxLength = 30 };
            foreach (var c in Categories.Known()) cat.Items.Add(c);
            cat.Text = Categories.Of(kind, name);
            Controls.Add(cat);
            Lbl("Listeden seç ya da yeni bir kategori adı yaz.", 24, 76, 352, 20, false);

            int lim; Settings.Limits.TryGetValue(key, out lim);
            Lbl("Günlük limit", 24, 110, 352, 20, true);
            var h = Num(24, 136, 0, 23, 1, lim / 60); Lbl("saat", 104, 142, 40, 20, false);
            var m = Num(156, 136, 0, 59, 5, lim % 60); Lbl("dakika  (0 = limit yok)", 236, 142, 150, 20, false);

            var cancel = Btn("İptal", false, 150, 206, 100); var save = Btn("Kaydet", true, 262, 206, 114);
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            save.Click += (s, e) =>
            {
                string c = SiteParse.Sanitize(cat.Text);
                string known = Categories.Known().FirstOrDefault(x => x.Equals(c, StringComparison.CurrentCultureIgnoreCase));
                if (known != null) c = known;
                if (c.Length == 0 || c == Categories.Guess(name)) Settings.Cats.Remove(key); else Settings.Cats[key] = c;
                int v = (int)h.Value * 60 + (int)m.Value;
                if (v > 0) Settings.Limits[key] = v; else Settings.Limits.Remove(key);
                Settings.Save();
                DialogResult = DialogResult.OK;
            };
            AcceptButton = save; CancelButton = cancel;
        }
    }

    // Mola hatırlatıcısı, haftalık özet ve tanımlı limitler
    class SettingsDialog : DarkDialog
    {
        public SettingsDialog() : base("Ayarlar", 440, 440)
        {
            var brk = Chk("Mola hatırlatıcısı", 24, 18, 390, Settings.BreakOn);
            Lbl("Aralıksız", 44, 54, 60, 20, false);
            var min = Num(108, 48, 10, 240, 5, Settings.BreakMinutes);
            Lbl("dakika çalışınca bildirim gelsin.", 190, 54, 230, 20, false);
            Lbl("5 dakika fare ve klavye kullanmazsan mola sayılır.", 44, 82, 370, 20, false);

            var week = Chk("Haftalık özet", 24, 116, 390, Settings.WeeklyOn);
            Lbl("Pazartesi 06:00'dan sonraki ilk kullanımda bildirim gelir.", 44, 144, 380, 20, false);

            Lbl("Günlük limitler", 24, 182, 390, 20, true);
            var keys = Settings.Limits.Keys.OrderBy(x => x.Substring(2)).ToList();
            var list = new ListBox { BackColor = Theme.Card, ForeColor = Theme.Text, BorderStyle = BorderStyle.None, Font = fBody, IntegralHeight = false,
                Location = new Point(S(24), S(208)), Size = new Size(S(392), S(108)) };
            foreach (var key in keys) list.Items.Add(key.Substring(2) + (key[0] == 'S' ? " (site)" : "") + "   ·   " + Theme.Fmt(Settings.Limits[key] * 60));
            Controls.Add(list);
            Lbl(keys.Count == 0 ? "Limit koymak için listede uygulama ya da sitenin sağındaki ⋯ simgesine tıkla." : "Yeni limit için listede satırın sağındaki ⋯ simgesine tıkla.", 24, 322, 392, 36, false);

            var del = Btn("Seçili limiti kaldır", false, 24, 380, 150); del.Enabled = false;
            var cancel = Btn("İptal", false, 200, 380, 96); var save = Btn("Kaydet", true, 306, 380, 110);
            var removed = new List<string>();
            list.SelectedIndexChanged += (s, e) => { del.Enabled = list.SelectedIndex >= 0; };
            del.Click += (s, e) =>
            {
                int i = list.SelectedIndex; if (i < 0) return;
                removed.Add(keys[i]); keys.RemoveAt(i); list.Items.RemoveAt(i);
            };
            cancel.Click += (s, e) => { DialogResult = DialogResult.Cancel; };
            save.Click += (s, e) =>
            {
                Settings.BreakOn = brk.Checked; Settings.BreakMinutes = (int)min.Value; Settings.WeeklyOn = week.Checked;
                foreach (var r in removed) Settings.Limits.Remove(r);
                Settings.Save();
                DialogResult = DialogResult.OK;
            };
            AcceptButton = save; CancelButton = cancel;
        }
    }

    static class Dialogs
    {
        static Form open;
        // Aynı anda tek ayar penceresi; Kaydet'e basıldıysa true
        public static bool Show(Func<Form> make)
        {
            if (open != null && !open.IsDisposed) { open.Activate(); return false; }
            using (open = make()) { try { return open.ShowDialog() == DialogResult.OK; } finally { open = null; } }
        }
    }
}
