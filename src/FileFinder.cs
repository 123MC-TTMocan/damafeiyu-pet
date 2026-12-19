using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using System.Windows.Forms.Integration;

// ==================== 找文件：能在面板里一层层点进去，图能看、视频能放 ====================
// 骨架参考小黑桌宠：上方搜索（支持拼音首字母），左边常用位置，右边卡片
// 不同点：双击文件夹 = 在里面进入；双击文件 = 在里面预览；Office 这类才交给默认软件

static class Py
{
    static readonly int[] start = {
        -20319, -20283, -19775, -19218, -18710, -18526, -18239, -17922,
        -17417, -16474, -16212, -15640, -15165, -14922, -14914, -14630,
        -14149, -14090, -13318, -12838, -12556, -11847, -11055
    };
    static readonly char[] letter = {
        'A','B','C','D','E','F','G','H','J','K','L','M','N',
        'O','P','Q','R','S','T','W','X','Y','Z'
    };
    static Encoding gb;
    static Encoding GB
    {
        get
        {
            if (gb == null)
            {
                try { gb = Encoding.GetEncoding(936); }
                catch { gb = Encoding.Default; }
            }
            return gb;
        }
    }

    public static char Initial(char c)
    {
        if (c < 128) return char.ToUpper(c);
        try
        {
            byte[] bs = GB.GetBytes(new char[] { c });
            if (bs.Length != 2) return '\0';
            int code = (bs[0] << 8) + bs[1] - 65536;
            for (int i = start.Length - 1; i >= 0; i--)
                if (code >= start[i]) return letter[i];
        }
        catch { }
        return '\0';
    }

    public static string Initials(string s)
    {
        if (s == null) return "";
        StringBuilder sb = new StringBuilder(s.Length);
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c < 128)
            {
                if (char.IsLetterOrDigit(c)) sb.Append(char.ToLower(c));
            }
            else
            {
                char p = Initial(c);
                if (p != '\0') sb.Append(char.ToLower(p));
            }
        }
        return sb.ToString();
    }
}

class DirItem
{
    public string Path;
    public string Name;
    public string Sub;
    public string Tail;
    public DateTime Last;
    public bool IsDir;
    public string Key;
}

class FileFinderForm : Form
{
    const int W = 980, H = 640;

    string petDir;
    TextBox search;
    ListView list;
    ImageList imgs;
    Label noneHint;

    List<DirItem> recent = new List<DirItem>();
    List<DirItem> children = new List<DirItem>();
    bool scanning = false;
    bool loadedOnce = false;

    string mode = "recent";
    string curPath = "";
    string curTitle = "最近做的";
    List<string[]> history = new List<string[]>();

    List<NavRow> nav = new List<NavRow>();
    int navHover = -1;
    int navSel = 0;

    Panel pv;
    Label pvName, pvInfo;
    Button pvClose, pvOpenFile;
    Panel host, bar;
    Button btnPlay;
    TrackBar track;
    Label lblTime;
    System.Windows.Forms.Timer mediaTick;
    System.Windows.Controls.MediaElement media;
    ElementHost mediaHost;
    bool seeking = false;
    string curFile = null;

    Rectangle closeRect, refreshRect, backRect;
    Font fTitle, fNav, fNavHead, fMain, fHint, fItem;

    [DllImport("user32.dll")] static extern bool ReleaseCapture();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    class NavRow
    {
        public string Text;
        public string Mode;
        public string Path;
        public bool Head;
        public Rectangle Rect;
        public int Icon;
    }

    public FileFinderForm(string dir)
    {
        petDir = dir;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(W, H);
        BackColor = Color.FromArgb(246, 249, 253);
        KeyPreview = true;
        AutoScaleMode = AutoScaleMode.None;
        ShowInTaskbar = true;
        Text = "找文件";

        fTitle = new Font("Microsoft YaHei UI", 13f, FontStyle.Bold);
        fNav = new Font("Microsoft YaHei UI", 10f);
        fNavHead = new Font("Microsoft YaHei UI", 8.5f);
        fMain = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
        fHint = new Font("Microsoft YaHei UI", 9f);
        fItem = new Font("Microsoft YaHei UI", 9f);

        BuildSearch();
        BuildList();
        BuildPreview();
        BuildNav();

        MouseMove += OnMove2;
        MouseDown += OnDown2;
        MouseLeave += delegate { if (navHover != -1) { navHover = -1; Invalidate(); } };
        KeyDown += delegate(object s, KeyEventArgs e) { HandleEsc(); };
        Shown += delegate { if (!loadedOnce) { loadedOnce = true; StartScan(); } };
    }

    void BuildSearch()
    {
        search = new TextBox();
        search.BorderStyle = BorderStyle.None;
        search.Font = new Font("Microsoft YaHei UI", 10.5f);
        search.ForeColor = Color.FromArgb(150, 158, 170);
        search.Text = "找文件或文件夹（拼音首字母也行）";
        search.SetBounds(60, 70, 860, 24);
        search.GotFocus += delegate
        {
            if (search.Text == "找文件或文件夹（拼音首字母也行）")
            {
                search.Text = "";
                search.ForeColor = Color.FromArgb(40, 46, 56);
            }
        };
        search.LostFocus += delegate
        {
            if (search.Text.Trim().Length == 0)
            {
                search.Text = "找文件或文件夹（拼音首字母也行）";
                search.ForeColor = Color.FromArgb(150, 158, 170);
            }
        };
        search.TextChanged += delegate { RefreshList(); };
        search.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Escape) HandleEsc();
            if (e.KeyCode == Keys.Enter && list.Items.Count > 0) OpenItem(list.Items[0]);
        };
        Controls.Add(search);
    }

    void BuildList()
    {
        imgs = new ImageList();
        imgs.ImageSize = new Size(48, 48);
        imgs.ColorDepth = ColorDepth.Depth32Bit;
        imgs.Images.Add(DrawFolder(Color.FromArgb(247, 199, 95), Color.FromArgb(255, 218, 120)));
        imgs.Images.Add(DrawFile(Color.FromArgb(243, 247, 252)));

        list = new ListView();
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Color.White;
        list.Font = fItem;
        list.View = View.LargeIcon;
        list.LargeImageList = imgs;
        list.MultiSelect = false;
        list.HideSelection = false;
        list.ShowGroups = true;
        list.SetBounds(212, 174, 752, 438);
        list.DoubleClick += delegate { if (list.SelectedItems.Count > 0) OpenItem(list.SelectedItems[0]); };
        list.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter && list.SelectedItems.Count > 0) OpenItem(list.SelectedItems[0]);
        };
        list.MouseUp += delegate(object s, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right && list.SelectedItems.Count > 0)
                ShowItemMenu((DirItem)list.SelectedItems[0].Tag, Cursor.Position);
        };
        Controls.Add(list);

        noneHint = new Label();
        noneHint.Font = fItem;
        noneHint.ForeColor = Color.FromArgb(150, 158, 170);
        noneHint.BackColor = Color.White;
        noneHint.TextAlign = ContentAlignment.MiddleCenter;
        noneHint.SetBounds(212, 174, 752, 438);
        noneHint.Text = "正在找…";
        Controls.Add(noneHint);
    }

    void BuildPreview()
    {
        int pvW = W - 228, pvH = H - 132;
        pv = new Panel();
        pv.BackColor = Color.White;
        pv.SetBounds(208, 112, pvW, pvH);
        pv.Visible = false;
        Controls.Add(pv);

        pvName = new Label();
        pvName.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
        pvName.ForeColor = Color.FromArgb(32, 42, 56);
        pvName.SetBounds(18, 12, pvW - 210, 26);
        pvName.AutoEllipsis = true;
        pv.Controls.Add(pvName);

        pvInfo = new Label();
        pvInfo.Font = fNavHead;
        pvInfo.ForeColor = Color.FromArgb(150, 162, 178);
        pvInfo.SetBounds(18, 38, pvW - 210, 20);
        pvInfo.AutoEllipsis = true;
        pv.Controls.Add(pvInfo);

        pvOpenFile = new Button();
        pvOpenFile.Text = "用默认程序打开";
        pvOpenFile.FlatStyle = FlatStyle.Flat;
        pvOpenFile.FlatAppearance.BorderColor = Color.FromArgb(210, 222, 238);
        pvOpenFile.Font = fHint;
        pvOpenFile.BackColor = Color.FromArgb(245, 249, 255);
        pvOpenFile.SetBounds(pvW - 200, 12, 130, 30);
        pvOpenFile.Click += delegate { if (curFile != null) OpenExternal(curFile); };
        pv.Controls.Add(pvOpenFile);

        pvClose = new Button();
        pvClose.Text = "✕";
        pvClose.FlatStyle = FlatStyle.Flat;
        pvClose.FlatAppearance.BorderSize = 0;
        pvClose.Font = new Font("Microsoft YaHei UI", 11f);
        pvClose.ForeColor = Color.FromArgb(70, 80, 95);
        pvClose.SetBounds(pvW - 58, 12, 34, 30);
        pvClose.Click += delegate { ClosePreview(); };
        pv.Controls.Add(pvClose);

        host = new Panel();
        host.BackColor = Color.FromArgb(250, 252, 255);
        host.SetBounds(18, 66, pvW - 36, pvH - 66 - 62);
        pv.Controls.Add(host);

        bar = new Panel();
        bar.BackColor = Color.White;
        bar.SetBounds(18, pvH - 62, pvW - 36, 40);
        bar.Visible = false;
        pv.Controls.Add(bar);

        btnPlay = new Button();
        btnPlay.Text = "▶ 播放";
        btnPlay.FlatStyle = FlatStyle.Flat;
        btnPlay.FlatAppearance.BorderColor = Color.FromArgb(210, 222, 238);
        btnPlay.Font = fHint;
        btnPlay.SetBounds(0, 4, 84, 30);
        btnPlay.Click += delegate { TogglePlay(); };
        bar.Controls.Add(btnPlay);

        track = new TrackBar();
        track.Minimum = 0;
        track.Maximum = 1000;
        track.TickStyle = TickStyle.None;
        track.SetBounds(92, 2, pvW - 36 - 92 - 132, 34);
        track.MouseDown += delegate { seeking = true; };
        track.MouseUp += delegate { seeking = false; SeekToTrack(); };
        bar.Controls.Add(track);

        lblTime = new Label();
        lblTime.Font = fHint;
        lblTime.ForeColor = Color.FromArgb(120, 132, 148);
        lblTime.TextAlign = ContentAlignment.MiddleRight;
        lblTime.SetBounds(pvW - 36 - 126, 10, 120, 20);
        lblTime.Text = "00:00 / 00:00";
        bar.Controls.Add(lblTime);

        mediaTick = new System.Windows.Forms.Timer();
        mediaTick.Interval = 300;
        mediaTick.Tick += delegate { TickMedia(); };
    }

    void BuildNav()
    {
        nav.Clear();
        int y = 124;
        AddNav("★  最近做的", "recent", "", false, 0, ref y);
        y += 10;
        AddNavHead("常用位置", ref y);
        AddNav("下载", "dir", Special("Downloads"), false, 2, ref y);
        AddNav("桌面", "dir", Special("Desktop"), false, 3, ref y);
        AddNav("文档", "dir", Special("Documents"), false, 4, ref y);
        y += 10;
        AddNavHead("常用文件夹", ref y);

        try
        {
            string[] fixedNames = { "桌宠", "软件", "微信文件", "作品", "GitHubRepos", "TurboWarp" };
            List<DirectoryInfo> dirs = new List<DirectoryInfo>();
            foreach (string d in Directory.GetDirectories("D:\\"))
            {
                DirectoryInfo di = new DirectoryInfo(d);
                string n = di.Name;
                if (n.StartsWith("$") || n.StartsWith(".") || n == "System Volume Information" || n == "WindowsApps"
                    || n == "Program Files" || n == "Program Files (x86)" || n == "msdownld.tmp" || n == "~1")
                    continue;
                dirs.Add(di);
            }
            List<string> order = new List<string>();
            for (int i = 0; i < fixedNames.Length; i++)
                for (int j = 0; j < dirs.Count; j++)
                    if (dirs[j].Name == fixedNames[i]) { order.Add(dirs[j].FullName); break; }

            dirs.Sort(delegate(DirectoryInfo a, DirectoryInfo b) { return b.LastWriteTime.CompareTo(a.LastWriteTime); });
            for (int i = 0; i < dirs.Count && order.Count < 8; i++)
                if (!order.Contains(dirs[i].FullName)) order.Add(dirs[i].FullName);

            for (int i = 0; i < order.Count; i++)
            {
                DirectoryInfo di = new DirectoryInfo(order[i]);
                AddNav(di.Name, "dir", di.FullName, false, 1, ref y);
            }
        }
        catch { }
    }

    void AddNav(string text, string mode, string path, bool head, int icon, ref int y)
    {
        NavRow r = new NavRow();
        r.Text = text; r.Mode = mode; r.Path = path; r.Head = head; r.Icon = icon;
        r.Rect = new Rectangle(24, y, 168, 34);
        nav.Add(r);
        y += 36;
    }

    void AddNavHead(string text, ref int y)
    {
        NavRow r = new NavRow();
        r.Text = text; r.Head = true; r.Rect = new Rectangle(30, y, 160, 22);
        nav.Add(r);
        y += 26;
    }

    static string Special(string which)
    {
        try
        {
            if (which == "Desktop") return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
            if (which == "Documents") return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            if (which == "Downloads") return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
        catch { }
        return "";
    }

    // ---------------- 导航 ----------------
    void GoRecent()
    {
        PushHistory();
        mode = "recent";
        curPath = "";
        curTitle = "最近做的";
        ClosePreview();
        if (recent.Count == 0) StartScan(); else RefreshList();
        Invalidate();
    }

    void Enter(string path, string title)
    {
        PushHistory();
        mode = "dir";
        curPath = path;
        curTitle = title;
        ClosePreview();
        LoadDir(path);
        Invalidate();
    }

    void PushHistory()
    {
        history.Add(new string[] { mode, curPath, curTitle });
        if (history.Count > 30) history.RemoveAt(0);
    }

    void Back()
    {
        if (history.Count == 0) return;
        string[] st = history[history.Count - 1];
        history.RemoveAt(history.Count - 1);
        ClosePreview();
        mode = st[0]; curPath = st[1]; curTitle = st[2];
        if (mode == "recent") RefreshList();
        else LoadDir(curPath);
        Invalidate();
    }

    void HandleEsc()
    {
        if (pv.Visible) { ClosePreview(); return; }
        if (history.Count > 0) { Back(); return; }
        Close();
    }

    // ---------------- 扫描 ----------------
    void StartScan()
    {
        if (scanning) return;
        scanning = true;
        noneHint.Text = "正在找…";
        noneHint.Visible = true;
        Thread t = new Thread(delegate()
        {
            List<DirItem> res = null;
            try { res = ScanRecent(); }
            catch { res = new List<DirItem>(); }
            try
            {
                Invoke(new MethodInvoker(delegate()
                {
                    recent = res;
                    scanning = false;
                    if (mode == "recent") RefreshList();
                }));
            }
            catch { }
        });
        t.IsBackground = true;
        t.Priority = ThreadPriority.BelowNormal;
        t.Start();
    }

    List<DirItem> ScanRecent()
    {
        List<DirItem> found = new List<DirItem>();
        HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTime cutoff = DateTime.Now.AddDays(-7);

        List<string> roots = new List<string>();
        roots.Add("D:\\");
        string desk = Special("Desktop"), docs = Special("Documents"), dl = Special("Downloads");
        if (desk.Length > 0) roots.Add(desk);
        if (docs.Length > 0) roots.Add(docs);
        if (dl.Length > 0) roots.Add(dl);
        string up = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        roots.Add(Path.Combine(up, "Videos"));
        roots.Add(Path.Combine(up, "Pictures"));

        foreach (string r in roots)
        {
            if (r.Length == 0 || !Directory.Exists(r)) continue;
            Walk(r, 0, cutoff, found, seen);
        }

        found.Sort(delegate(DirItem a, DirItem b) { return b.Last.CompareTo(a.Last); });
        if (found.Count > 80) found = found.GetRange(0, 80);
        for (int i = 0; i < found.Count; i++) FillNew(found[i]);
        return found;
    }

    static readonly string[] skipNames = {
        "$RECYCLE.BIN", "System Volume Information", "WindowsApps", "msdownld.tmp", "~1",
        "node_modules", ".git", ".vs", "Program Files", "Program Files (x86)", "Temp",
        "System32", "WinSxS", "Installer", "assembly", "Package Cache"
    };

    void Walk(string dir, int depth, DateTime cutoff, List<DirItem> found, HashSet<string> seen)
    {
        if (depth > 3) return;
        string[] subs;
        try { subs = Directory.GetDirectories(dir); }
        catch { return; }

        for (int i = 0; i < subs.Length; i++)
        {
            string p = subs[i];
            DirectoryInfo di;
            try { di = new DirectoryInfo(p); } catch { continue; }
            string n = di.Name;
            if (n.StartsWith(".")) continue;
            bool skip = false;
            for (int k = 0; k < skipNames.Length; k++) if (n == skipNames[k]) { skip = true; break; }
            if (skip) continue;
            try
            {
                if ((di.Attributes & FileAttributes.Hidden) != 0) continue;
                if ((di.Attributes & FileAttributes.System) != 0) continue;
            }
            catch { }

            if (di.LastWriteTime >= cutoff && seen.Add(p))
            {
                DirItem it = new DirItem();
                it.Path = p;
                it.Name = n;
                it.IsDir = true;
                it.Last = di.LastWriteTime;
                it.Sub = ParentText(p);
                found.Add(it);
            }
            Walk(p, depth + 1, cutoff, found, seen);
        }
    }

    static string ParentText(string path)
    {
        try
        {
            DirectoryInfo di = new DirectoryInfo(path);
            if (di.Parent == null) return di.FullName;
            return "在 " + di.Parent.Name;
        }
        catch { return ""; }
    }

    void FillNew(DirItem d)
    {
        int cnt = 0;
        DateTime latest = d.Last;
        try
        {
            string[] files = Directory.GetFiles(d.Path);
            int lim = files.Length;
            if (lim > 400) lim = 400;
            for (int i = 0; i < lim; i++)
            {
                try
                {
                    DateTime t = File.GetLastWriteTime(files[i]);
                    if (t > latest) latest = t;
                    if (t.Date == DateTime.Today) cnt++;
                }
                catch { }
            }
        }
        catch { }
        d.Last = latest;
        if (cnt > 0) d.Tail = cnt + " 个新 · " + latest.ToString("HH:mm");
        else d.Tail = latest.ToString("MM-dd HH:mm");
        d.Key = (d.Name + "|" + Py.Initials(d.Name) + "|" + d.Path).ToLower();
    }

    // ---------------- 读目录 ----------------
    void LoadDir(string path)
    {
        children = new List<DirItem>();
        noneHint.Text = "正在读…";
        noneHint.Visible = true;
        try
        {
            string[] subs = Directory.GetDirectories(path);
            for (int i = 0; i < subs.Length; i++)
            {
                DirectoryInfo di;
                try { di = new DirectoryInfo(subs[i]); } catch { continue; }
                DirItem it = new DirItem();
                it.Path = di.FullName;
                it.Name = di.Name;
                it.IsDir = true;
                it.Last = di.LastWriteTime;
                it.Sub = "文件夹";
                it.Tail = di.LastWriteTime.ToString("MM-dd HH:mm");
                it.Key = (di.Name + "|" + Py.Initials(di.Name) + "|" + di.FullName).ToLower();
                children.Add(it);
            }
            string[] fs = Directory.GetFiles(path);
            for (int i = 0; i < fs.Length; i++)
            {
                FileInfo fi;
                try { fi = new FileInfo(fs[i]); } catch { continue; }
                DirItem it = new DirItem();
                it.Path = fi.FullName;
                it.Name = fi.Name;
                it.IsDir = false;
                it.Last = fi.LastWriteTime;
                it.Sub = SizeText(fi.Length);
                it.Tail = fi.LastWriteTime.ToString("MM-dd HH:mm");
                it.Key = (fi.Name + "|" + Py.Initials(fi.Name) + "|" + fi.FullName).ToLower();
                children.Add(it);
            }
        }
        catch (Exception ex)
        {
            noneHint.Text = "这个文件夹打不开：" + ex.Message;
        }
        children.Sort(delegate(DirItem a, DirItem b)
        {
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
        });
        RefreshList();
    }

    static string SizeText(long b)
    {
        if (b < 1024) return b + " B";
        if (b < 1024 * 1024) return (b / 1024) + " KB";
        if (b < 1024L * 1024 * 1024) return (b / 1024.0 / 1024.0).ToString("0.0") + " MB";
        return (b / 1024.0 / 1024.0 / 1024.0).ToString("0.0") + " GB";
    }

    // ---------------- 刷新卡片 ----------------
    string Query()
    {
        string t = search.Text.Trim();
        if (t.Length == 0 || t == "找文件或文件夹（拼音首字母也行）") return "";
        return t.ToLower();
    }

    void RefreshList()
    {
        string q = Query();
        list.BeginUpdate();
        list.Items.Clear();
        list.Groups.Clear();

        if (mode == "recent")
        {
            if (recent.Count == 0)
            {
                list.EndUpdate();
                noneHint.Text = scanning ? "正在找…" : "最近七天没动过什么文件夹";
                noneHint.Visible = true;
                Invalidate();
                return;
            }
            ListViewGroup g1 = new ListViewGroup("今天");
            ListViewGroup g2 = new ListViewGroup("昨天");
            ListViewGroup g3 = new ListViewGroup("更早（近 7 天）");
            list.Groups.Add(g1); list.Groups.Add(g2); list.Groups.Add(g3);
            DateTime today = DateTime.Today;
            for (int i = 0; i < recent.Count; i++)
            {
                DirItem d = recent[i];
                if (q.Length > 0 && d.Key.IndexOf(q) < 0) continue;
                ListViewItem it = MakeItem(d);
                if (d.Last.Date == today) it.Group = g1;
                else if (d.Last.Date == today.AddDays(-1)) it.Group = g2;
                else it.Group = g3;
                list.Items.Add(it);
            }
            for (int i = list.Groups.Count - 1; i >= 0; i--)
                if (list.Groups[i].Items.Count == 0) list.Groups.RemoveAt(i);
        }
        else
        {
            for (int i = 0; i < children.Count; i++)
            {
                DirItem d = children[i];
                if (q.Length > 0 && d.Key.IndexOf(q) < 0) continue;
                list.Items.Add(MakeItem(d));
            }
        }

        list.EndUpdate();
        if (list.Items.Count == 0)
        {
            noneHint.Text = q.Length > 0 ? "没找到带「" + search.Text.Trim() + "」的" : "这儿是空的";
            noneHint.Visible = true;
        }
        else
        {
            noneHint.Visible = false;
        }
        Invalidate();
    }

    ListViewItem MakeItem(DirItem d)
    {
        ListViewItem it = new ListViewItem();
        it.Text = d.Name + "\n" + d.Sub + "\n" + d.Tail;
        it.ImageIndex = d.IsDir ? 0 : 1;
        it.Tag = d;
        it.ToolTipText = d.Path;
        return it;
    }

    void OpenItem(ListViewItem it)
    {
        DirItem d = it.Tag as DirItem;
        if (d == null) return;
        if (d.IsDir) Enter(d.Path, d.Name);
        else ShowPreview(d);
    }

    void ShowItemMenu(DirItem d, Point at)
    {
        if (d == null) return;
        ContextMenuStrip cm = new ContextMenuStrip();
        cm.Font = new Font("Microsoft YaHei UI", 9.5f);

        if (d.IsDir)
        {
            ToolStripMenuItem enter = new ToolStripMenuItem("进去看看");
            enter.Click += delegate { Enter(d.Path, d.Name); };
            cm.Items.Add(enter);
            ToolStripMenuItem inExp = new ToolStripMenuItem("在资源管理器中打开");
            inExp.Click += delegate { try { Process.Start("explorer.exe", "\"" + d.Path + "\""); } catch { } };
            cm.Items.Add(inExp);
        }
        else
        {
            ToolStripMenuItem pview = new ToolStripMenuItem("在这里预览");
            pview.Click += delegate { ShowPreview(d); };
            cm.Items.Add(pview);
            ToolStripMenuItem withDef = new ToolStripMenuItem("用默认程序打开");
            withDef.Click += delegate { OpenExternal(d.Path); };
            cm.Items.Add(withDef);
            ToolStripMenuItem showIn = new ToolStripMenuItem("在资源管理器中显示");
            showIn.Click += delegate { try { Process.Start("explorer.exe", "/select,\"" + d.Path + "\""); } catch { } };
            cm.Items.Add(showIn);
        }

        ToolStripMenuItem copyPath = new ToolStripMenuItem("复制完整路径");
        copyPath.Click += delegate { try { Clipboard.SetText(d.Path); } catch { } };
        cm.Items.Add(copyPath);
        ToolStripMenuItem copyName = new ToolStripMenuItem("复制名字");
        copyName.Click += delegate { try { Clipboard.SetText(d.Name); } catch { } };
        cm.Items.Add(copyName);
        cm.Show(at);
    }

    void OpenExternal(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { MessageBox.Show("打不开：" + ex.Message, "找文件"); }
    }

    // ---------------- 预览 ----------------
    static string Ext(string path)
    {
        try { return Path.GetExtension(path).ToLower(); } catch { return ""; }
    }

    static bool IsImage(string e) { return e == ".png" || e == ".jpg" || e == ".jpeg" || e == ".bmp" || e == ".gif" || e == ".ico" || e == ".tif" || e == ".tiff"; }
    static bool IsVideo(string e) { return e == ".mp4" || e == ".mkv" || e == ".avi" || e == ".mov" || e == ".wmv" || e == ".flv" || e == ".m4v" || e == ".webm" || e == ".ts"; }
    static bool IsAudio(string e) { return e == ".mp3" || e == ".wav" || e == ".flac" || e == ".m4a" || e == ".aac" || e == ".ogg" || e == ".wma"; }
    static bool IsText(string e)
    {
        return e == ".txt" || e == ".md" || e == ".ini" || e == ".log" || e == ".json" || e == ".xml"
            || e == ".cs" || e == ".js" || e == ".html" || e == ".htm" || e == ".css" || e == ".bat"
            || e == ".ps1" || e == ".py" || e == ".csv" || e == ".reg" || e == ".yml" || e == ".yaml";
    }

    void ShowPreview(DirItem d)
    {
        ClearHost();
        curFile = d.Path;
        string e = Ext(d.Path);
        pvName.Text = d.Name;
        pvInfo.Text = d.Path;
        pv.Visible = true;
        pv.BringToFront();
        list.Visible = false;
        noneHint.Visible = false;
        bar.Visible = false;

        if (IsImage(e))
        {
            PictureBox pb = new PictureBox();
            pb.Dock = DockStyle.Fill;
            pb.BackColor = Color.FromArgb(250, 252, 255);
            pb.SizeMode = PictureBoxSizeMode.Zoom;
            try { pb.Image = LoadImageNoLock(d.Path); } catch { }
            if (pb.Image == null) { pb.Dispose(); ShowTip("这张图打不开，可能格式不支持"); }
            else
            {
                host.Controls.Add(pb);
                try
                {
                    FileInfo fi = new FileInfo(d.Path);
                    pvInfo.Text = d.Path + "   ·   " + pb.Image.Width + "×" + pb.Image.Height + "   ·   " + SizeText(fi.Length);
                }
                catch { }
            }
        }
        else if (IsVideo(e) || IsAudio(e))
        {
            bar.Visible = true;
            track.Value = 0;
            lblTime.Text = "00:00 / 00:00";
            PlayMedia(d.Path, IsAudio(e));
        }
        else if (IsText(e))
        {
            RichTextBox rtb = new RichTextBox();
            rtb.Dock = DockStyle.Fill;
            rtb.BorderStyle = BorderStyle.None;
            rtb.ReadOnly = true;
            rtb.BackColor = Color.White;
            rtb.Font = new Font("Consolas", 10f);
            rtb.WordWrap = false;
            rtb.Text = ReadTextSmart(d.Path, 400000);
            host.Controls.Add(rtb);
        }
        else
        {
            ShowTip("「" + e.TrimStart('.').ToUpper() + "」这种得交给外面的软件打开\n\n点右上角「用默认程序打开」");
        }
    }

    void ShowTip(string text)
    {
        Label tip = new Label();
        tip.Dock = DockStyle.Fill;
        tip.TextAlign = ContentAlignment.MiddleCenter;
        tip.Font = new Font("Microsoft YaHei UI", 10f);
        tip.ForeColor = Color.FromArgb(140, 152, 168);
        tip.BackColor = Color.FromArgb(250, 252, 255);
        tip.Text = text;
        host.Controls.Add(tip);
    }

    static Image LoadImageNoLock(string path)
    {
        using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
        {
            byte[] buf = new byte[fs.Length];
            int total = 0;
            while (total < buf.Length)
            {
                int n = fs.Read(buf, total, buf.Length - total);
                if (n <= 0) break;
                total += n;
            }
            using (MemoryStream ms = new MemoryStream(buf))
                return Image.FromStream(ms);
        }
    }

    static string ReadTextSmart(string path, int maxBytes)
    {
        try
        {
            byte[] buf;
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                int len = (int)Math.Min(fs.Length, maxBytes);
                buf = new byte[len];
                int total = 0;
                while (total < len)
                {
                    int n = fs.Read(buf, total, len - total);
                    if (n <= 0) break;
                    total += n;
                }
            }
            string s = null;
            try
            {
                UTF8Encoding strict = new UTF8Encoding(false, true);
                s = strict.GetString(buf);
            }
            catch { }
            if (s == null)
            {
                try { s = Encoding.GetEncoding(936).GetString(buf); }
                catch { s = Encoding.Default.GetString(buf); }
            }
            return s;
        }
        catch (Exception ex) { return "读不出来：" + ex.Message; }
    }

    void PlayMedia(string path, bool audioOnly)
    {
        try
        {
            mediaHost = new ElementHost();
            mediaHost.Dock = DockStyle.Fill;
            media = new System.Windows.Controls.MediaElement();
            media.LoadedBehavior = System.Windows.Controls.MediaState.Manual;
            media.UnloadedBehavior = System.Windows.Controls.MediaState.Manual;
            media.ScrubbingEnabled = true;
            media.Stretch = System.Windows.Media.Stretch.Uniform;
            media.MediaOpened += delegate { mediaTick.Start(); };
            media.MediaEnded += delegate { try { btnPlay.Text = "▶ 播放"; } catch { } };
            media.MediaFailed += delegate
            {
                try
                {
                    bar.Visible = false;
                    ClearHost();
                    ShowTip("这个视频的编码放不了（系统缺解码器）\n\n点右上角「用默认程序打开」");
                }
                catch { }
            };
            mediaHost.Child = media;
            host.Controls.Add(mediaHost);

            media.Source = new Uri(path);
            if (audioOnly)
            {
                Label tip = new Label();
                tip.Dock = DockStyle.Bottom;
                tip.Height = 36;
                tip.TextAlign = ContentAlignment.MiddleCenter;
                tip.Font = new Font("Microsoft YaHei UI", 10f);
                tip.BackColor = Color.FromArgb(250, 252, 255);
                tip.ForeColor = Color.FromArgb(120, 132, 148);
                tip.Text = "♪ 正在放音频（只出声，没有画面）";
                host.Controls.Add(tip);
            }
            btnPlay.Text = "❚❚ 暂停";
            media.Play();
        }
        catch (Exception ex)
        {
            ShowTip("播放器起不来：" + ex.Message + "\n\n点右上角「用默认程序打开」");
        }
    }

    void TogglePlay()
    {
        if (media == null) return;
        try
        {
            bool ended = false;
            try { ended = media.NaturalDuration.HasTimeSpan && media.Position >= media.NaturalDuration.TimeSpan; }
            catch { }
            if (ended)
            {
                media.Position = TimeSpan.Zero;
                media.Play();
                btnPlay.Text = "❚❚ 暂停";
                return;
            }
            if (playing)
            {
                media.Pause();
                btnPlay.Text = "▶ 播放";
                playing = false;
            }
            else
            {
                media.Play();
                btnPlay.Text = "❚❚ 暂停";
                playing = true;
            }
        }
        catch { }
    }

    bool playing = true;

    void SeekToTrack()
    {
        if (media == null) return;
        try
        {
            if (!media.NaturalDuration.HasTimeSpan) return;
            double total = media.NaturalDuration.TimeSpan.TotalSeconds;
            media.Position = TimeSpan.FromSeconds(total * track.Value / 1000.0);
        }
        catch { }
    }

    void TickMedia()
    {
        if (media == null) return;
        try
        {
            if (media.NaturalDuration.HasTimeSpan)
            {
                TimeSpan total = media.NaturalDuration.TimeSpan;
                TimeSpan pos = media.Position;
                if (!seeking && total.TotalSeconds > 0)
                    track.Value = (int)(pos.TotalSeconds / total.TotalSeconds * 1000);
                lblTime.Text = Fmt(pos) + " / " + Fmt(total);
            }
        }
        catch { }
    }

    static string Fmt(TimeSpan t)
    {
        if (t.TotalHours >= 1) return (int)t.TotalHours + ":" + t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
        return t.Minutes.ToString("00") + ":" + t.Seconds.ToString("00");
    }

    void CloseMedia()
    {
        try { mediaTick.Stop(); } catch { }
        try { if (media != null) { media.Stop(); media.Close(); media.Source = null; } } catch { }
        media = null;
        playing = true;
        try
        {
            if (mediaHost != null)
            {
                host.Controls.Remove(mediaHost);
                mediaHost.Dispose();
            }
        }
        catch { }
        mediaHost = null;
    }

    void ClearHost()
    {
        CloseMedia();
        for (int i = host.Controls.Count - 1; i >= 0; i--)
        {
            Control c = host.Controls[i];
            host.Controls.RemoveAt(i);
            try
            {
                PictureBox pb = c as PictureBox;
                if (pb != null && pb.Image != null) pb.Image.Dispose();
                c.Dispose();
            }
            catch { }
        }
    }

    void ClosePreview()
    {
        ClearHost();
        curFile = null;
        bar.Visible = false;
        pv.Visible = false;
        list.Visible = true;
        Invalidate();
    }

    // ---------------- 画 ----------------
    static GraphicsPath Round(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    void Fill(Graphics g, Rectangle r, int rad, Color c)
    {
        using (GraphicsPath p = Round(r, rad))
        using (SolidBrush b = new SolidBrush(c))
            g.FillPath(b, p);
    }

    void Stroke(Graphics g, Rectangle r, int rad, Color c, float w)
    {
        using (GraphicsPath p = Round(r, rad))
        using (Pen pen = new Pen(c, w))
            g.DrawPath(pen, p);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        using (SolidBrush bg = new SolidBrush(Color.FromArgb(246, 249, 253)))
            g.FillRectangle(bg, ClientRectangle);

        using (SolidBrush tb = new SolidBrush(Color.FromArgb(30, 40, 55)))
            g.DrawString("找文件", fTitle, tb, 20, 16);

        using (SolidBrush hb = new SolidBrush(Color.FromArgb(140, 150, 165)))
        {
            string hint = "双击进去 · 右键更多 · Esc 返回";
            SizeF sz = g.MeasureString(hint, fHint);
            g.DrawString(hint, fHint, hb, W - 108 - sz.Width, 22);
        }

        refreshRect = new Rectangle(W - 96, 14, 40, 26);
        closeRect = new Rectangle(W - 44, 14, 30, 26);
        using (StringFormat sf = new StringFormat())
        {
            sf.Alignment = StringAlignment.Center;
            sf.LineAlignment = StringAlignment.Center;
            using (SolidBrush nb = new SolidBrush(Color.FromArgb(90, 105, 125)))
                g.DrawString("刷新", fHint, nb, new RectangleF(refreshRect.X, refreshRect.Y, refreshRect.Width, refreshRect.Height), sf);
            using (SolidBrush xb = new SolidBrush(Color.FromArgb(70, 80, 95)))
            using (Font xf = new Font("Microsoft YaHei UI", 12f))
                g.DrawString("✕", xf, xb, new RectangleF(closeRect.X, closeRect.Y, closeRect.Width, closeRect.Height), sf);
        }

        Rectangle srect = new Rectangle(20, 56, W - 40, 44);
        Fill(g, srect, 12, Color.White);
        Stroke(g, srect, 12, Color.FromArgb(222, 232, 244), 1.4f);
        using (Pen p = new Pen(Color.FromArgb(150, 162, 178), 1.8f))
        {
            g.DrawEllipse(p, 32, 68, 13, 13);
            g.DrawLine(p, 44, 80, 50, 86);
        }

        Rectangle nrect = new Rectangle(20, 112, 176, H - 132);
        Fill(g, nrect, 14, Color.White);

        if (!pv.Visible)
        {
            Rectangle crect = new Rectangle(208, 112, W - 228, H - 132);
            Fill(g, crect, 14, Color.White);
        }

        for (int i = 0; i < nav.Count; i++)
        {
            NavRow r = nav[i];
            if (r.Head)
            {
                using (SolidBrush hb = new SolidBrush(Color.FromArgb(150, 162, 178)))
                    g.DrawString(r.Text, fNavHead, hb, r.Rect.X, r.Rect.Y + 4);
                continue;
            }
            bool sel = (i == navSel);
            if (sel) Fill(g, r.Rect, 9, Color.FromArgb(226, 238, 252));
            else if (i == navHover) Fill(g, r.Rect, 9, Color.FromArgb(240, 245, 251));

            Color fc = sel ? Color.FromArgb(38, 92, 168) : Color.FromArgb(58, 68, 82);
            using (SolidBrush b = new SolidBrush(fc))
                g.DrawString(r.Text, fNav, b, r.Rect.X + 30, r.Rect.Y + 7);

            DrawNavIcon(g, r, 30, r.Rect.Y + 8, sel);
        }

        if (!pv.Visible)
        {
            if (history.Count > 0)
            {
                backRect = new Rectangle(222, 124, 26, 26);
                using (SolidBrush b = new SolidBrush(Color.FromArgb(60, 74, 92)))
                using (Font bf = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold))
                    g.DrawString("←", bf, b, backRect.X + 2, backRect.Y);
            }
            else backRect = Rectangle.Empty;

            int tx = history.Count > 0 ? 254 : 222;
            string head = mode == "recent" ? "最近做的" : curTitle;
            using (SolidBrush b = new SolidBrush(Color.FromArgb(32, 42, 56)))
                g.DrawString(head, fMain, b, tx, 126);
            using (SolidBrush b = new SolidBrush(Color.FromArgb(150, 162, 178)))
                g.DrawString(mode == "recent"
                    ? ("共 " + list.Items.Count + " 个文件夹 · 近 7 天")
                    : ("共 " + list.Items.Count + " 项"), fHint, b, tx + 80, 131);

            if (mode == "dir" && curPath.Length > 0)
            {
                using (SolidBrush b = new SolidBrush(Color.FromArgb(165, 176, 190)))
                    g.DrawString(curPath, fNavHead, b, 222, 154);
            }
        }
    }

    void DrawNavIcon(Graphics g, NavRow r, int x, int y, bool sel)
    {
        Color c = sel ? Color.FromArgb(52, 116, 200) : Color.FromArgb(140, 158, 180);
        if (r.Icon == 0)
        {
            PointF[] pts = new PointF[10];
            for (int i = 0; i < 10; i++)
            {
                double ang = -Math.PI / 2 + i * Math.PI / 5;
                float rad = (i % 2 == 0) ? 6.2f : 2.7f;
                pts[i] = new PointF(x + 7 + (float)(Math.Cos(ang) * rad), y + 7 + (float)(Math.Sin(ang) * rad));
            }
            using (SolidBrush b = new SolidBrush(c)) g.FillPolygon(b, pts);
            return;
        }
        if (r.Icon == 2)
        {
            using (Pen p = new Pen(c, 1.9f))
            {
                g.DrawLine(p, x + 7, y + 1, x + 7, y + 9);
                g.DrawLine(p, x + 3, y + 6, x + 7, y + 10);
                g.DrawLine(p, x + 11, y + 6, x + 7, y + 10);
                g.DrawLine(p, x + 2, y + 12, x + 12, y + 12);
            }
            return;
        }
        if (r.Icon == 3)
        {
            using (Pen p = new Pen(c, 1.7f))
            {
                g.DrawRectangle(p, x + 1, y + 1, 12, 9);
                g.DrawLine(p, x + 5, y + 13, x + 9, y + 13);
                g.DrawLine(p, x + 7, y + 10, x + 7, y + 13);
            }
            return;
        }
        if (r.Icon == 4)
        {
            using (Pen p = new Pen(c, 1.7f))
            {
                g.DrawRectangle(p, x + 2, y, 10, 13);
                g.DrawLine(p, x + 4, y + 4, x + 10, y + 4);
                g.DrawLine(p, x + 4, y + 7, x + 10, y + 7);
                g.DrawLine(p, x + 4, y + 10, x + 8, y + 10);
            }
            return;
        }
        using (SolidBrush b = new SolidBrush(c))
        {
            g.FillRectangle(b, x + 1, y + 3, 6, 3);
            g.FillRectangle(b, x + 1, y + 5, 12, 8);
        }
    }

    void OnMove2(object s, MouseEventArgs e)
    {
        int h = -1;
        for (int i = 0; i < nav.Count; i++)
            if (!nav[i].Head && nav[i].Rect.Contains(e.Location)) { h = i; break; }
        if (h != navHover) { navHover = h; Cursor = h >= 0 ? Cursors.Hand : Cursors.Default; Invalidate(); }
    }

    void OnDown2(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        if (closeRect.Contains(e.Location)) { Close(); return; }
        if (refreshRect.Contains(e.Location)) { ClosePreview(); StartScan(); return; }
        if (!pv.Visible && history.Count > 0 && backRect.Contains(e.Location)) { Back(); return; }

        for (int i = 0; i < nav.Count; i++)
        {
            if (nav[i].Head) continue;
            if (nav[i].Rect.Contains(e.Location))
            {
                navSel = i;
                if (nav[i].Mode == "recent") GoRecent();
                else Enter(nav[i].Path, nav[i].Text);
                Invalidate();
                return;
            }
        }

        if (e.Y < 52) DragMove();
    }

    void DragMove()
    {
        try { ReleaseCapture(); SendMessage(Handle, 0xA1, 0x2, 0); } catch { }
    }

    protected override void SetBoundsCore(int x, int y, int width, int height, BoundsSpecified specified)
    {
        base.SetBoundsCore(x, y, W, H, specified);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        CloseMedia();
        base.OnFormClosing(e);
    }

    // ---------------- 图标 ----------------
    static Bitmap DrawFolder(Color back, Color front)
    {
        Bitmap b = new Bitmap(48, 48);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (GraphicsPath p1 = Round2(new Rectangle(4, 9, 20, 12), 4))
            using (SolidBrush br = new SolidBrush(Color.FromArgb(235, 180, 74)))
                g.FillPath(br, p1);
            using (GraphicsPath p2 = Round2(new Rectangle(4, 15, 40, 26), 5))
            using (SolidBrush br = new SolidBrush(back))
                g.FillPath(br, p2);
            using (GraphicsPath p3 = Round2(new Rectangle(6, 19, 36, 20), 4))
            using (SolidBrush br = new SolidBrush(front))
                g.FillPath(br, p3);
        }
        return b;
    }

    static Bitmap DrawFile(Color fill)
    {
        Bitmap b = new Bitmap(48, 48);
        using (Graphics g = Graphics.FromImage(b))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using (GraphicsPath p = Round2(new Rectangle(10, 6, 28, 36), 4))
            using (SolidBrush br = new SolidBrush(fill))
                g.FillPath(br, p);
            using (GraphicsPath p = Round2(new Rectangle(10, 6, 28, 36), 4))
            using (Pen pen = new Pen(Color.FromArgb(196, 210, 226), 1.6f))
                g.DrawPath(pen, p);
            using (Pen pen = new Pen(Color.FromArgb(200, 214, 230), 1.6f))
            {
                g.DrawLine(pen, 16, 20, 32, 20);
                g.DrawLine(pen, 16, 26, 32, 26);
                g.DrawLine(pen, 16, 32, 26, 32);
            }
        }
        return b;
    }

    static GraphicsPath Round2(Rectangle r, int rad)
    {
        GraphicsPath p = new GraphicsPath();
        int d = rad * 2;
        if (d > r.Width) d = r.Width;
        if (d > r.Height) d = r.Height;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
