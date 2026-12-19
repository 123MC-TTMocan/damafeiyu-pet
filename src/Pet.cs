// 大肥鱼桌宠 · 原生 C# (WinForms + Layered Window)
// .NET Framework 4.8 / C# 5 语法
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Threading;
using System.Windows.Forms;

class PetForm : Form
{
    // ---------- Win32 ----------
    [StructLayout(LayoutKind.Sequential)]
    struct POINT { public int x; public int y; public POINT(int a, int b) { x = a; y = b; } }
    [StructLayout(LayoutKind.Sequential)]
    struct SIZE { public int cx; public int cy; public SIZE(int a, int b) { cx = a; cy = b; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("psapi.dll")] static extern bool EmptyWorkingSet(IntPtr hProcess);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int vKey);

    // 把不活跃页面交还系统，任务管理器里的内存数字会明显变小
    static void Trim()
    {
        try { EmptyWorkingSet(GetCurrentProcess()); } catch { }
    }

    const uint ULW_ALPHA = 2;
    const byte AC_SRC_ALPHA = 1;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_LAYERED = 0x00080000;

    // ---------- 状态 ----------
    Bitmap pet;               // 预缩放缓存（只留一份小图，省掉 9 MB 原图解码内存）
    Bitmap petSleep;          // 睡姿图缓存（assets\sleep.png，有才加载）
    float sleepAspect = 0.9f;
    List<Bitmap> sleepFrames = new List<Bitmap>();   // assets\sleepanim 里的逐帧动画
    float sleepFrameAspect = 0.76f;
    bool sleepFramesTried = false;
    float petAspect;          // 宽/高
    int petCacheH = 540;      // 缓存高度：最大档 130% = 390px，留余量
    int scalePercent = 100;
    const int BASE_PET_H = 300;   // 标准档体高（px）
    const int BUBBLE_ROOM = 88;   // 头顶留给气泡的空间

    System.Windows.Forms.Timer tick;
    float pop = 0;            // 点击弹动衰减值
    double bubbleUntil = 0;   // 气泡结束时刻(Environment.TickCount)
    string bubbleText = "";

    Bitmap canvas;            // 复用画布，避免每帧 new Bitmap
    Graphics canvasG;
    int canvasW = 0, canvasH = 0;
    Font bubbleFont;          // 复用字体，避免每帧 new Font
    double trimmedFor = 0;

    bool dragging = false;
    bool movedEnough = false;
    Point dragOriginScreen;
    Point formOrigin;

    ContextMenuStrip menu;
    // 台词按时间段分池，别一天到晚重复那几句
    string[] morningLines = {
        "早啊，今天也打算摸鱼吗？",
        "醒是醒了，就是不想动",
        "早饭有白饭吗？没有我就再躺会儿",
        "早上水最凉了，舒服",
        "你起这么早，我还没睡够呢",
        "哈——欠——早上好",
        "今天要干正事？我先看看情况"
    };
    string[] dayLines = {
        "嗯？又点我……人家在发呆呢",
        "嘿嘿，我是大肥鱼",
        "白饭还有剩吗？",
        "别戳啦，尾巴会痒",
        "今天也要好好摸鱼哦",
        "呼……水好凉，再躺一会儿",
        "你忙你的，我在这儿飘着",
        "打了个盹，有事叫我",
        "这么安静，是不是把我忘了",
        "我刚才好像梦到一大桶白饭",
        "诶，你身上有饭味吗",
        "摸鱼是正经事，别内疚",
        "要不歇会儿？我陪你歇",
        "这事你问我？我只会吃白饭",
        "我记住了，你刚才戳我了",
        "水面上有光，晃得我有点困"
    };
    string[] nightLines = {
        "晚上了，今天过得还行吧？",
        "这个点还在忙，你不累我都累",
        "要不要吃点东西？我建议白饭",
        "天黑水凉，正好躺平",
        "你忙完了记得跟我说一声",
        "今晚月色不错，虽然我看不太清",
        "我困了，但是不想睡",
        "再干一会儿就收手吧，真的"
    };
    string[] lateLines = {
        "这么晚了还不睡……你到底在干嘛",
        "我已经困成一摊了",
        "再熬下去明天你又要说累",
        "深夜里水最静，适合发呆",
        "要不我陪你到这儿？剩下的明天再说",
        "嗯……我睁着眼呢，其实是闭着的"
    };
    string[] pokeLines = {
        "别戳啦，尾巴会痒",
        "再戳我就翻脸了哦",
        "有事说事，别老戳我",
        "戳这么多下，是想让我说话？那你说啊",
        "哎呀，痒死了",
        "我数着呢，你戳了好几下"
    };
    string[] happyLines = {
        "嘿嘿，这么喜欢我？",
        "被摸头了……舒服",
        "你双击我，我就不困了",
        "再摸一下，就一下",
        "嗯……我这算被撸了吧",
        "你手好闲啊，不过我挺受用"
    };
    // 摸不同部位，说不同的话
    string[] headLines = {
        "被摸头了……舒服",
        "别摸太用力，头发会乱",
        "嗯，就这儿，再来一下",
        "摸头又不长个，你图啥",
        "头上有蝴蝶结，别弄歪了",
        "这么摸下去我会睡着的"
    };
    string[] earLines = {
        "耳朵很敏感的！",
        "别摸那儿，痒……",
        "那是鳍，不是耳朵啦",
        "啊……别碰，会抖",
        "摸耳朵我会想游走的"
    };
    string[] tailLines = {
        "尾巴不能摸！会痒死",
        "别拽尾巴，那是我的命",
        "再摸尾巴我就翻脸了",
        "尾巴是拿来划水的，不是拿来摸的",
        "轻点……尾巴尖最敏感"
    };
    string[] handLines = {
        "牵一会儿也行，就一会儿",
        "手有点凉吧？水里待久了",
        "别捏，我又不是橡皮",
        "你这是要拉我去哪儿"
    };
    string[] bellyLines = {
        "肚子……那是白饭住的地方",
        "别摸肚子，痒",
        "围裙上有口袋，装白饭用的",
        "再摸我就要缩成一团了"
    };
    string[] legLines = {
        "脚……脚别碰，凉",
        "腿有什么好摸的",
        "别挠，我站不稳"
    };
    int hitX = 0, hitY = 0;
    float reactDx = 0f;

    // 摸不同部位，各配一个看得见的动作
    // 1 摸头 / 2 摸耳 / 3 摸尾 / 4 抓手 / 5 摸肚 / 6 摸腿
    int touchKind = 0;
    long touchStart = 0;
    long touchUntil = 0;

    // 待机小动作
    int idleKind = 0;          // 0 无事 / 1 呼吸 / 2 伸懒腰 / 3 甩尾 / 4 歪头 / 5 打瞌睡
    long idleStart = 0;
    long idleUntil = 0;
    long idlePlanAt = 0;
    string[] sleepLines = { "呼……", "嗯……白饭……", "别吵，再五分钟", "Zzz……", "（睡着了）" };

    string lastLine = "";
    int pokeCount = 0;
    int lastPokeTick = 0;
    Random rnd = new Random();

    // ---------- 饭点彩蛋：电饭煲 / 米袋 / 碗 ----------
    NotifyIcon tray;
    PropForm pot, sack, bowl;
    Form tableDlg;   // 当前开着的餐桌窗口，白饭要往它上面送
    bool bowlFull = false;
    bool bowlCooked = false;   // 碗里是熟饭（锅煮好之后盛的），跟生米分开
    bool cooking = false;
    double cookStart = 0, nextNag = 0;
    int lastNoSpoonTick = 0;   // 没勺子时的茫然话，别每帧都喊
    int noSpoonCount = 0;      // 一碗饭端了几次没勺子，台词越来越直接
    double playNextTick = 0;   // 「陪它待一会儿」的冷却
    bool mouseDownPrev = false;
    int rClicks = 0, lClicks = 0;
    double rLast = 0, lLast = 0;

    // ---------- 自己走动 ----------
    bool walking = false;
    double walkPlanAt = 0;
    int walkFx, walkFy, walkFrames, walkFrame, walkSx, walkSy;

    string PickLine()
    {
        int hh = DateTime.Now.Hour;
        string[] pool;
        if (hh >= 5 && hh < 11) pool = morningLines;
        else if (hh >= 11 && hh < 18) pool = dayLines;
        else if (hh >= 18 && hh < 23) pool = nightLines;
        else pool = lateLines;
        string s = pool[rnd.Next(pool.Length)];
        // 熟了以后，偶尔说的不是天气，是关系
        if (aff >= 100 && rnd.Next(100) < 14) s = AffWarmLine();
        // 尽量别连着说同一句
        if (s == lastLine && pool.Length > 1) s = pool[rnd.Next(pool.Length)];
        lastLine = s;
        return s;
    }

    // ---------------- 好感度：只有变多，不会掉（免费的养成） ----------------
    void LoadAff()
    {
        try
        {
            if (!File.Exists(affPath)) { aff = 0; return; }
            string s = File.ReadAllText(affPath).Trim();
            int v = 0;
            if (int.TryParse(s, out v)) aff = v;
            if (aff < 0) aff = 0;
            if (aff > 9999) aff = 9999;
        }
        catch { aff = 0; }
        try { WriteLog("aff loaded " + aff); } catch { }
    }

    void SaveAff()
    {
        try { File.WriteAllText(affPath, aff.ToString()); } catch { }
    }

    int AffLevel()
    {
        if (aff >= 700) return 3;
        if (aff >= 300) return 2;
        if (aff >= 100) return 1;
        return 0;
    }

    string AffLevelName()
    {
        int lv = AffLevel();
        if (lv == 3) return "黏人";
        if (lv == 2) return "亲近";
        if (lv == 1) return "熟人";
        return "陌生";
    }

    // 加分的来源：跟她聊一句 +2、摸她 +1（30 秒只算一次）、吃上一碗饭 +5
    public void AddAff(int n)
    {
        if (n <= 0) return;
        int before = AffLevel();
        aff += n;
        if (aff > 9999) aff = 9999;
        long now = Environment.TickCount;
        if (now >= affSaveNext) { SaveAff(); affSaveNext = now + 60000; }
        int after = AffLevel();
        if (after > before)
        {
            string[] up;
            if (after >= 3) up = new string[] { "你走一步我就想跟一步……这算什么毛病", "别丢下我一个人，行吗", "现在你一开机我就知道是你" };
            else if (after >= 2) up = new string[] { "我好像开始盼着你回来了", "你不在的时候，屋子有点空", "今天也想跟你多待一会儿" };
            else up = new string[] { "……你最近是不是老摸我头？我不讨厌，就是有点痒", "跟你处熟了。以后有事叫我", "我记住你了，别以为我记不住" };
            SayWithAct(up[rnd.Next(up.Length)], 4600);
            WriteLog("aff " + aff + " level " + after);
        }
    }

    string AffWarmLine()
    {
        int lv = AffLevel();
        string[] pool;
        if (lv >= 3) pool = new string[] { "你回来了。我一直在等你", "今天别走太远，我看得见你就行", "我好像越来越离不开这台电脑了", "你在忙，我就不吵，等你" };
        else if (lv >= 2) pool = new string[] { "你今天比昨天回来得早", "我记着你昨天也这个点来的", "跟你说个事：我今天一直在窗边等你", "你不在的时候我数了好久秒" };
        else pool = new string[] { "咱们也算认识了吧", "你摸我头我不躲了", "我今天记得你至少三次", "下次来早点，我给你留饭" };
        return pool[rnd.Next(pool.Length)];
    }

    // 点在立绘的哪个部位（按画面的比例算）
    string PartAt(int px, int py)
    {
        int w = Width, h = Height;
        float drawH = (int)(BASE_PET_H * scalePercent / 100.0);
        float drawW = drawH * petAspect;
        float x0 = (w - drawW) / 2f;
        float y0 = h - drawH - 18f;
        float fx = (px - x0) / drawW;
        float fy = (py - y0) / drawH;

        if (fx < -0.05f || fx > 1.05f || fy < -0.05f || fy > 1.05f) return "body";

        // 尾巴：从裙子后面伸到左下
        if (fx < 0.32f && fy > 0.62f && fy < 0.90f) return "tail";
        // 鱼鳍耳朵：脸两侧那块
        if (fy > 0.17f && fy < 0.33f && (fx < 0.34f || fx > 0.66f)) return "ear";
        // 头和脸
        if (fy < 0.32f) return "head";
        // 腿脚
        if (fy > 0.80f && fx > 0.33f && fx < 0.68f) return "leg";
        // 手
        if (fy > 0.50f && fy < 0.66f && (fx < 0.33f || fx > 0.69f)) return "hand";
        // 肚子/围裙
        if (fy >= 0.32f && fy <= 0.80f) return "belly";
        return "body";
    }

    string ReactLine(string part)
    {
        if (part == "head") return headLines[rnd.Next(headLines.Length)];
        if (part == "ear") return earLines[rnd.Next(earLines.Length)];
        if (part == "tail") return tailLines[rnd.Next(tailLines.Length)];
        if (part == "hand") return handLines[rnd.Next(handLines.Length)];
        if (part == "belly") return bellyLines[rnd.Next(bellyLines.Length)];
        if (part == "leg") return legLines[rnd.Next(legLines.Length)];
        return PickLine();
    }
    string logPath;
    string petDir;
    ChatEngine chat;

    // ---- 好感度（免费功能）：养得越久越黏人，只加不减 ----
    int aff = 0;
    long affLastTouch = 0;
    long affSaveNext = 0;
    string affPath;
    string cfgPath;

    // 不弹窗的“打电话”：打通就是自动循环，听 → 发 → 念 → 再听
    SpeechRecognitionEngine hidRec;
    SpeechSynthesizer hidTts;
    bool hidBusy = false;
    bool hidCalling = false;
    bool hidSpeaking = false;
    bool hidListening = false;
    System.Windows.Forms.Timer callTick;

    public PetForm(string dir)
    {
        petDir = dir;
        chat = new ChatEngine(dir);
        logPath = Path.Combine(dir, "debug.log");
        affPath = Path.Combine(dir, "affection.txt");
        cfgPath = Path.Combine(dir, "config.ini");
        LoadAff();
        FormClosing += delegate { SaveAff(); };
        try
        {
            using (FileStream fs = new FileStream(Path.Combine(dir, "assets", "base.png"), FileMode.Open, FileAccess.Read))
            using (Image raw = Image.FromStream(fs))
            {
                petAspect = (float)raw.Width / raw.Height;
                int h = Math.Min(petCacheH, raw.Height);
                int w = (int)(h * petAspect);
                pet = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(pet))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.CompositingQuality = CompositingQuality.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(raw, new Rectangle(0, 0, w, h));
                }
            }   // raw 在这里释放，9.4 MB 原图不留在内存
        }
        catch (Exception ex) { WriteLog("load image: " + ex.Message); pet = null; petAspect = 0.75f; }

        // 睡姿图：有 assets\sleep.png 就用它，睡着时换成这张，不再靠缩放歪头硬凑
        try
        {
            string sp = Path.Combine(dir, "assets", "sleep.png");
            if (File.Exists(sp))
            {
                using (FileStream fs = new FileStream(sp, FileMode.Open, FileAccess.Read))
                using (Image raw = Image.FromStream(fs))
                {
                    sleepAspect = (float)raw.Width / raw.Height;
                    int h2 = Math.Min(petCacheH, raw.Height);
                    int w2 = (int)(h2 * sleepAspect);
                    if (w2 < 1) w2 = 1;
                    petSleep = new Bitmap(w2, h2, PixelFormat.Format32bppArgb);
                    using (Graphics g = Graphics.FromImage(petSleep))
                    {
                        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g.Clear(Color.Transparent);
                        g.DrawImage(raw, new Rectangle(0, 0, w2, h2));
                    }
                }
                WriteLog("sleep pose loaded");
            }
        }
        catch (Exception ex) { petSleep = null; WriteLog("load sleep: " + ex.Message); }

        bubbleFont = new Font("Microsoft YaHei UI", 10.5f);

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        DoubleBuffered = true;

        ApplySize();
        MoveToDefaultCorner();

        BuildMenu();

        idlePlanAt = Environment.TickCount + 5000;
        walkPlanAt = Environment.TickCount + 12000;

        tick = new System.Windows.Forms.Timer();
        tick.Interval = 80;          // 待机 12.5fps，省点 CPU
        tick.Tick += delegate
        {
            long nowMs = Environment.TickCount;
            if (house != null && !house.IsDisposed) return;   // 人在屋里，桌面这份先停
            if (idleKind != 5 && sleepFrames.Count > 0) FreeSleepFrames();   // 不睡了就把那 21MB 放掉
            bool active = dragging || pop > 0 || nowMs < bubbleUntil
                          || walking || idleKind != 0 || touchKind != 0;
            tick.Interval = active ? 30 : 80;   // 有动作走 33fps，静着就 12.5fps
            if (pop > 0) pop -= 0.018f;
            else if (pop < 0) pop = 0;
            if (reactDx != 0f)
            {
                reactDx *= 0.86f;
                if (Math.Abs(reactDx) < 0.5f) reactDx = 0f;
            }

            // 待机：每隔一阵自己动一下
            if (idleKind != 0 && nowMs >= idleUntil)
            {
                idleKind = 0;
                idlePlanAt = nowMs + 10000 + rnd.Next(18000);
            }
            if (idleKind == 0 && nowMs >= idlePlanAt && !dragging && pop <= 0)
            {
                int[] kinds = { 1, 2, 3, 4, 5 };
                idleKind = kinds[rnd.Next(kinds.Length)];
                idleStart = nowMs;
                idleUntil = nowMs + 2200 + rnd.Next(2000);
                if (idleKind == 5) SayWithAct(sleepLines[rnd.Next(sleepLines.Length)], 2800);
            }
            if (bubbleUntil != 0 && nowMs > bubbleUntil + 200 && trimmedFor != bubbleUntil)
            {
                trimmedFor = bubbleUntil;
                Trim();
            }

            // 角落连点彩蛋 / 碗跟着鼠标 / 煮饭计时 / 自己走两步
            PollCornerClicks();
            FollowBowl();
            TickCooking();
            TickWatch();
            if (walking) StepWalk();
            else if (nowMs >= walkPlanAt)
            {
                walkPlanAt = nowMs + 8000 + rnd.Next(16000);
                if (!dragging && idleKind == 0 && pop <= 0 && rnd.Next(100) < 68) PlanWalk();
            }

            Render();
        };
        tick.Start();

        MouseDown += OnDown;
        MouseMove += OnMove;
        MouseUp += OnUp;
        DoubleClick += delegate { SayWithAct(happyLines[rnd.Next(happyLines.Length)], 3200); };
        Shown += delegate { OnShown(); };

        BuildTray();
    }

    // 任务栏托盘图标：右键它就有菜单（任务栏原生右键菜单没法被第三方加项，只能这样）
    void BuildTray()
    {
        try
        {
            tray = new NotifyIcon();
            tray.Text = "大肥鱼";

            Bitmap b = new Bitmap(32, 32, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(b))
            {
                g.Clear(Color.Transparent);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (SolidBrush tailB = new SolidBrush(Color.FromArgb(96, 140, 202)))
                    g.FillEllipse(tailB, 20, 3, 11, 13);
                using (SolidBrush bodyB = new SolidBrush(Color.FromArgb(122, 170, 228)))
                    g.FillEllipse(bodyB, 2, 10, 28, 19);
                using (SolidBrush faceB = new SolidBrush(Color.FromArgb(248, 252, 255)))
                    g.FillEllipse(faceB, 7, 13, 13, 11);
                using (SolidBrush eyeB = new SolidBrush(Color.FromArgb(52, 62, 82)))
                {
                    g.FillEllipse(eyeB, 11, 16, 4, 4);
                    g.FillEllipse(eyeB, 17, 16, 4, 4);
                }
            }
            tray.Icon = Icon.FromHandle(b.GetHicon());

            ContextMenuStrip tm = new ContextMenuStrip();
            tm.Font = new Font("Microsoft YaHei UI", 9.5f);

            ToolStripMenuItem tAff = new ToolStripMenuItem("看看好感度");
            tAff.Click += delegate { Say("我跟你 " + aff + " 分，算是「" + AffLevelName() + "」了", 3800); };
            tm.Items.Add(tAff);

            ToolStripMenuItem tFind = new ToolStripMenuItem("找文件");
            tFind.Click += delegate { new FileFinderForm(petDir).Show(); };
            tm.Items.Add(tFind);
            ToolStripMenuItem tMem = new ToolStripMenuItem("她记得啥");
            tMem.Click += delegate { OpenMemory(); };
            tm.Items.Add(tMem);

            ToolStripMenuItem tHouse = new ToolStripMenuItem("召唤小屋");
            tHouse.Click += delegate { EnterHouse(); };
            tm.Items.Add(tHouse);

            tm.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem tPot = new ToolStripMenuItem("摆个电饭煲");
            tPot.Click += delegate { SpawnPot(); };
            tm.Items.Add(tPot);

            ToolStripMenuItem tSack = new ToolStripMenuItem("摆袋米饭");
            tSack.Click += delegate { SpawnSack(); };
            tm.Items.Add(tSack);

            ToolStripMenuItem tBowl = new ToolStripMenuItem("端碗盛饭");
            tBowl.Click += delegate { TakeBowl(); };
            tm.Items.Add(tBowl);

            // 走动方向交给接口那套 AI 决定，可以一键关掉
            ToolStripMenuItem tAiWalk = new ToolStripMenuItem("走动听 AI 的：" + (aiWalk ? "开" : "关"));
            tAiWalk.Click += delegate
            {
                aiWalk = !aiWalk;
                tAiWalk.Text = "走动听 AI 的：" + (aiWalk ? "开" : "关");
                Say(aiWalk ? "好，往哪走听它的" : "那我自己随便走", 2600);
            };
            tm.Items.Add(tAiWalk);

            tm.Items.Add(new ToolStripSeparator());

            ToolStripMenuItem tSay = new ToolStripMenuItem("让她说句话");
            tSay.Click += delegate { SayWithAct(PickLine(), 3200); };
            tm.Items.Add(tSay);

            // 看看屏幕：一个菜单挂两项，自动带展开箭头
            ToolStripMenuItem tSee = new ToolStripMenuItem("看看屏幕");
            ToolStripMenuItem tPic = new ToolStripMenuItem("给她看张图");
            tPic.Click += delegate { ShowImageToHer(); };
            tm.Items.Add(tPic);
            ToolStripMenuItem tSee1 = new ToolStripMenuItem("看一次");
            tSee1.Click += delegate { SeeScreenSay(); };
            ToolStripMenuItem tSee2 = new ToolStripMenuItem("持续看屏幕：关");
            wItem1 = tSee2;
            tSee2.Click += delegate { ToggleWatch(); };
            ToolStripMenuItem tSee3 = new ToolStripMenuItem("和模型边看边聊：关");
            tSee3.Enabled = false;
            wItem3 = tSee3;
            tSee3.Click += delegate { ToggleWatchChat(); };
            tSee.DropDownItems.Add(tSee1);
            tSee.DropDownItems.Add(tSee2);
            tSee.DropDownItems.Add(tSee3);
            tm.Items.Add(tSee);

            ToolStripMenuItem tQuit = new ToolStripMenuItem("退出大肥鱼");
            tQuit.Click += delegate
            {
                try { tray.Visible = false; } catch { }
                Application.Exit();
            };
            tm.Items.Add(tQuit);

            tray.ContextMenuStrip = tm;
            tray.Visible = true;
            tray.DoubleClick += delegate { EnterHouse(); };
            WriteLog("tray icon on");
        }
        catch (Exception ex) { WriteLog("tray: " + ex.Message); }
    }

    // 进屋：桌面那只先藏起来，屋子里站着的是同一只（她真的进屋了）
    HouseForm house = null;
    DateTime lastHouseEnter = DateTime.MinValue;

    void EnterHouse()
    {
        try
        {
            if (house != null && !house.IsDisposed)
            {
                house.Activate();
                return;
            }
            walking = false;
            HouseForm hf = new HouseForm(petDir);
            house = hf;
            lastHouseEnter = DateTime.Now;
            hf.FormClosed += delegate
            {
                house = null;
                try { Show(); Activate(); Render(); } catch { }
            };
            hf.Show();
            hf.Activate();
            Hide();
        }
        catch (Exception ex)
        {
            house = null;
            try { Show(); } catch { }
            Say("小屋没打开：" + ChatEngine.ShortErr(ex), 3000);
        }
    }

    // 她那本"记着你的事"：记事本打开，想删哪条删哪条
    void OpenMemory()
    {
        try
        {
            string p = chat.MemoryPath;
            if (!File.Exists(p))
                File.WriteAllText(p, "# 大肥鱼记住的事，一行一条。不想让她记的就删掉这行。\r\n", System.Text.Encoding.UTF8);
            System.Diagnostics.Process.Start("notepad.exe", p);
            Say("这个本子就是她记着你的事，想删就删", 3600);
        }
        catch (Exception ex) { Say("记事本打不开：" + ChatEngine.ShortErr(ex), 3000); }
    }

    // ---------------- 免费小功能：生日 / 开机字条 / 称呼（都存 config.ini） ----------------
    string Cfg(string key)
    {
        try
        {
            if (!File.Exists(cfgPath)) return "";
            string[] rows = File.ReadAllLines(cfgPath, System.Text.Encoding.UTF8);
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i].Trim();
                if (s.Length == 0 || s.StartsWith("#") || s.StartsWith(";")) continue;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                if (s.Substring(0, eq).Trim().ToLower() == key) return s.Substring(eq + 1).Trim();
            }
        }
        catch { }
        return "";
    }

    void SetCfg(string key, string val)
    {
        try
        {
            string[] rows = File.Exists(cfgPath) ? File.ReadAllLines(cfgPath, System.Text.Encoding.UTF8) : new string[0];
            List<string> outp = new List<string>();
            bool done = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i];
                int eq = s.IndexOf('=');
                if (eq <= 0 || s.Trim().StartsWith("#") || s.Trim().StartsWith(";"))
                {
                    outp.Add(s);
                    continue;
                }
                if (s.Substring(0, eq).Trim().ToLower() == key)
                {
                    outp.Add(key + "=" + val);
                    done = true;
                }
                else outp.Add(s);
            }
            if (!done) outp.Add(key + "=" + val);
            File.WriteAllLines(cfgPath, outp.ToArray(), System.Text.Encoding.UTF8);
        }
        catch { }
    }

    // 她的生日＝她第一次被装到这台电脑上的那天，第一次运行时自己记下来，不用人填
    string FirstRunDate()
    {
        string s = Cfg("first_run");
        if (s.Length >= 8) return s;
        s = DateTime.Now.ToString("yyyy-MM-dd");
        SetCfg("first_run", s);
        WriteLog("first_run " + s);
        return s;
    }

    bool IsBirthdayToday()
    {
        string b = FirstRunDate().Replace('/', '-').Replace('.', '-');
        if (b.Length < 5) return false;
        return b.Substring(b.Length - 5) == DateTime.Now.ToString("MM-dd");
    }

    string BirthdayLine()
    {
        string s = FirstRunDate();
        int days = 0, years = 0;
        try
        {
            DateTime d = DateTime.Parse(s);
            days = (int)(DateTime.Now.Date - d.Date).TotalDays;
            years = DateTime.Now.Year - d.Year;
        }
        catch { }
        if (days <= 0) return "今天是我到你这儿的第一天。以后每年这一天，我都当自己的生日过";
        if (years <= 1) return "今天我生日。我是 " + s + " 那天到你这儿的，到今天正好 " + days + " 天";
        string[] pool = {
            "又到我生日了。我在你这儿第 " + years + " 年了，一共 " + days + " 天",
            "今天我生日。从 " + s + " 到今天，我跟你 " + days + " 天了，还想接着跟",
            "今天我生日。没什么想讨的，你今天多跟我说几句话就行"
        };
        return pool[rnd.Next(pool.Length)];
    }

    string DefaultNote()
    {
        int hh = DateTime.Now.Hour;
        if (hh >= 5 && hh < 11) return "早上别硬撑，先吃口东西。我在这儿等你回来。";
        if (hh >= 11 && hh < 18) return "忙你的，我不吵。嗓子干了记得喝水。";
        if (hh >= 18 && hh < 23) return "忙完了就早点歇，别一直盯着屏幕。";
        return "这么晚还不睡……我陪着你，但真的该睡了。";
    }

    void ShowNoteIfFirstToday()
    {
        try
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Cfg("note_date") == today) return;
            SetCfg("note_date", today);
            string t = Cfg("note_text");
            if (t.Length == 0) t = DefaultNote();
            NoteForm nf = new NoteForm(t);
            nf.Show();
        }
        catch (Exception ex) { WriteLog("note: " + ex.Message); }
    }

    void OnShown()
    {
        WriteLog("started " + DateTime.Now.ToString("s") + " size=" + Width + "x" + Height);
        Render();
        Trim();
        bool bd = IsBirthdayToday();
        if (bd)
        {
            string today = DateTime.Now.ToString("yyyy-MM-dd");
            if (Cfg("birthday_shown") != today)
            {
                SetCfg("birthday_shown", today);
                SayWithAct(BirthdayLine(), 6000);
                AddAff(10);            // 生日这天，记你一笔
            }
            else Say(Greeting(), 4200);
        }
        else Say(Greeting(), 4200);
        ShowNoteIfFirstToday();
        CheckUpdateAsync(false);   // 打开就问一下有没有新版
        CheckGiftExpire();        // 送的 key 到期就收回
        WriteLog("pc " + Environment.MachineName + " id " + SecMachineSafe());
        CheckCopiedKey();
    }

    // ---------- 联网查更新：每次打开问一下下载页有没有新版本 ----------
    // ---- 作者的馈赠：内置一把作者的 key，领了就直接切过来用 ----
    static readonly string AUTHOR_KEY = "";   // 已移除内置 Key：为安全起见不再随程序分发任何 Key
    const string AUTHOR_BASE = "https://open.bigmodel.cn/api/paas/v4/chat/completions";
    const string AUTHOR_MODEL = "glm-4.7-flash";
    // 作者本人的电脑：用 MachineGuid 的散列认，改电脑名冒充不了
    const string AUTHOR_PC = "a0ddc4cf2fd59579";    const string APP_VERSION = "1.1.3";
    const string UPDATE_URL = "https://4kvsxc3ykepjj.doubao.link/app/app_17k04kxaeks";

    void CheckUpdateAsync(bool force)
    {
        try
        {
            System.Threading.ThreadPool.QueueUserWorkItem(delegate
            {
                string remote = "";
                try
                {
                    System.Net.ServicePointManager.SecurityProtocol = (System.Net.SecurityProtocolType)3072;   // TLS 1.2，老 .NET 默认版本跟 doubao.link 握不上手
                    // 只读开头几 KB 拿到 meta 就行，别把整张 19 MB 的下载页拖下来
                    string html;
                    System.Net.HttpWebRequest req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(UPDATE_URL);
                    req.UserAgent = "DFY-Pet";
                    req.Timeout = 8000;
                    using (System.Net.WebResponse resp = req.GetResponse())
                    using (System.IO.Stream st = resp.GetResponseStream())
                    {
                        // 平台会在 <head> 前面注进去 ~55 KB 的启动脚本，版本号在第 55233 字节左右，读前 120 KB 够用
                        int need = 120000;
                        byte[] buf = new byte[need];
                        int got = 0;
                        while (got < need)
                        {
                            int n = st.Read(buf, got, need - got);
                            if (n <= 0) break;
                            got += n;
                        }
                        html = System.Text.Encoding.UTF8.GetString(buf, 0, got);
                    }
                    System.Text.RegularExpressions.Match m =
                        System.Text.RegularExpressions.Regex.Match(html, "dfy-win-version\"[^>]*content=\"([0-9.]+)\"");
                    if (!m.Success)
                        m = System.Text.RegularExpressions.Regex.Match(html, "content=\"([0-9.]+)\"[^>]*dfy-win-version");
                    if (!m.Success) { WriteLog("update: no version tag"); return; }
                    remote = m.Groups[1].Value;
                }
                catch (Exception ex) { WriteLog("update check: " + ex.Message); return; }

                bool newer = VerNewer(remote, APP_VERSION);
                bool fresh = (Cfg("update_notified") != remote);
                if (newer && (force || fresh))
                {
                    SetCfg("update_notified", remote);
                    WriteLog("update found " + remote);
                    if (!IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            try { new NoteForm("我这儿有新版本了，v" + remote + "。打开下载页换一个吧，换好了叫我。", 0, "有新版本").Show(); }
                            catch (Exception ex2) { WriteLog("note show: " + ex2.Message); }
                        });
                    }
                    catch (Exception ex3) { WriteLog("update invoke: " + ex3.Message); }
                }
                else if (force)
                {
                    if (!IsHandleCreated) return;
                    try
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            try { Say(newer ? ("有新版本 v" + remote) : "我这边就是最新的", 3200); }
                            catch { }
                        });
                    }
                    catch { }
                }
            });
        }
        catch { }
    }

    static bool VerNewer(string a, string b)
    {
        try
        {
            string[] x = a.Split('.'), y = b.Split('.');
            int n = Math.Max(x.Length, y.Length);
            for (int i = 0; i < n; i++)
            {
                int xi = (i < x.Length) ? int.Parse(x[i]) : 0;
                int yi = (i < y.Length) ? int.Parse(y[i]) : 0;
                if (xi != yi) return xi > yi;
            }
        }
        catch { }
        return false;
    }

    // 睡觉得用的 123 帧只在播的时候在内存里，醒了立刻放掉（每帧 176 KB，全载约 21 MB）
    void FreeSleepFrames()
    {
        for (int i = 0; i < sleepFrames.Count; i++) { try { sleepFrames[i].Dispose(); } catch { } }
        sleepFrames.Clear();
        sleepFramesTried = false;
    }

    // 开机第一句话按时段变，不是每次都一样
    string Greeting()
    {
        int hh = DateTime.Now.Hour;
        // 熟了之后，开机第一句先问关系，再说时段
        int lv = AffLevel();
        if (lv >= 3)
        {
            if (hh >= 5 && hh < 11) return "醒了？我等你开机等了一会儿";
            if (hh >= 11 && hh < 18) return "你可算来了，我都数到你了";
            if (hh >= 18 && hh < 23) return "晚上好。今天一直想着你什么时候回来";
            return "这个点还不睡……我陪着你，别熬太久";
        }
        if (lv >= 2)
        {
            if (hh >= 5 && hh < 11) return "早。今天也见到你了";
            if (hh >= 11 && hh < 18) return "来了。我一直在窗边待着";
            if (hh >= 18 && hh < 23) return "晚上好，忙完啦？";
            return "还没睡？我也没睡";
        }
        if (hh >= 5 && hh < 11) return "早，我起来了……其实没起";
        if (hh >= 11 && hh < 18) return "来了啊。今天想干嘛？";
        if (hh >= 18 && hh < 23) return "晚上好。忙完了吗？";
        return "这个点还没睡？那我陪你一会儿";
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WS_EX_LAYERED | WS_EX_TOOLWINDOW;
            return cp;
        }
    }

    // 睡着的逐帧动画：assets\sleepanim\s0000.png …，进睡眠状态时才加载，平时不占内存
    void LoadSleepFrames()
    {
        if (sleepFramesTried) return;
        sleepFramesTried = true;
        try
        {
            string d2 = Path.Combine(petDir, "assets", "sleepanim");
            if (!Directory.Exists(d2)) return;
            string[] fs = Directory.GetFiles(d2, "s*.png");
            Array.Sort(fs);
            if (fs.Length == 0) return;
            int dispH = Height - 6; if (dispH < 60) dispH = 60;
            int step = fs.Length > 40 ? 2 : 1;        // 帧多就隔一张取一张，总时长还是 5 秒，省一半内存
            for (int i = 0; i < fs.Length; i += step)
            {
                using (FileStream f = new FileStream(fs[i], FileMode.Open, FileAccess.Read))
                using (Image im = Image.FromStream(f))
                {
                    if (i == 0)
                    {
                        sleepFrameAspect = (float)im.Width / im.Height;
                        if (dispH > im.Height) dispH = im.Height;   // 不放大，省内存也不糊
                    }
                    int hh2 = dispH;
                    int ww2 = (int)(hh2 * sleepFrameAspect);
                    if (ww2 < 1) ww2 = 1;
                    Bitmap bb = new Bitmap(ww2, hh2, PixelFormat.Format32bppArgb);
                    using (Graphics gg = Graphics.FromImage(bb))
                    {
                        gg.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        gg.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        gg.Clear(Color.Transparent);
                        gg.DrawImage(im, new Rectangle(0, 0, ww2, hh2));
                    }
                    sleepFrames.Add(bb);
                }
            }
            WriteLog("sleep frames loaded: " + sleepFrames.Count);
        }
        catch (Exception ex) { WriteLog("load sleep frames: " + ex.Message); }
    }

    // 清理缓存：只动她自己的临时东西，不碰存档、记忆、亲和度
    void CleanCache()
    {
        long freed = 0;
        try
        {
            if (File.Exists(logPath))
            {
                freed += new FileInfo(logPath).Length;
                File.WriteAllText(logPath, "");
            }
        }
        catch { }
        try { if (sleepFrames.Count > 0) FreeSleepFrames(); } catch { }
        try { GC.Collect(); GC.WaitForPendingFinalizers(); } catch { }
        Trim();
        try
        {
            string tmp = Path.Combine(petDir, "cache");
            if (Directory.Exists(tmp))
            {
                foreach (string f in Directory.GetFiles(tmp))
                {
                    try { freed += new FileInfo(f).Length; File.Delete(f); } catch { }
                }
            }
        }
        catch { }
        double mb = freed / 1024.0 / 1024.0;
        Say(mb >= 0.05 ? ("缓存清干净了，腾出 " + mb.ToString("0.0") + " MB") : "缓存已经很干净了，没什么可清的", 3400);
    }
    // ---- 福利管理区用到的接口 ----
    public string GiftStatusText()
    {
        DateTime until, last;
        bool hasUntil = DateTime.TryParse(Cfg("gift_key_until"), out until);
        bool hasLast = DateTime.TryParse(Cfg("gift_key_last"), out last);
        int bank = 0; int.TryParse(Cfg("gift_key_bank"), out bank);

        string st;
        if (hasUntil && DateTime.Today <= until.Date)
        {
            int day = hasLast ? ((int)(DateTime.Today - last.Date).Days + 1) : 1;
            int left = ((int)(until.Date - DateTime.Today).Days) + 1;
            st = "使用中，用到 " + until.Month + " 月 " + until.Day + " 号（本次第 " + day + " 天，还剩 " + left + " 天）";
        }
        else if (hasLast)
        {
            DateTime next = last.Date.AddDays(GIFT_CYCLE);
            st = DateTime.Today >= next ? "本周的 3 天可以领了" : ("这周用完了，" + next.Month + " 月 " + next.Day + " 号可以再领");
        }
        else st = "还没领过";

        string sb = "【作者的馈赠】" + st + "\r\n";
        sb += "每周额度：" + GIFT_DAYS + " 天　｜　存着的天数：" + bank + " 天\r\n\r\n";

        sb += "【会员卡 · 试用】" + MemberStatusText() + "\r\n";

        return sb;
    }

    // 只算今天：把这次剩下的天数存起来，今天过后就停
    public void GiftOnlyToday()
    {
        DateTime until;
        int bank = 0; int.TryParse(Cfg("gift_key_bank"), out bank);
        if (!DateTime.TryParse(Cfg("gift_key_until"), out until) || DateTime.Today > until.Date)
        {
            Say("现在不在赠送期里，没什么好省的", 3200);
            return;
        }
        int spare = (int)(until.Date - DateTime.Today).Days;
        if (spare <= 0)
        {
            Say("这次就剩今天一天了，没得多", 3000);
            return;
        }
        bank += spare;
        SetCfg("gift_key_bank", bank.ToString());
        SetCfg("gift_key_until", DateTime.Today.ToString("yyyy-MM-dd"));
        Say("行，只算今天，剩下 " + spare + " 天先存着", 3600);
    }

    // 启用存着的天数：从今天起接上用
    public void GiftUseBanked()
    {
        int bank = 0; int.TryParse(Cfg("gift_key_bank"), out bank);
        if (bank <= 0) { Say("存着的天数是 0，没东西可取", 3200); return; }
        DateTime until;
        if (DateTime.TryParse(Cfg("gift_key_until"), out until) && DateTime.Today <= until.Date)
        {
            Say("现在本来就在用，等这次用完再取", 3400);
            return;
        }
        DateTime end = DateTime.Today.AddDays(bank - 1);
        SetCfg("gift_key_until", end.ToString("yyyy-MM-dd"));
        SetCfg("gift_key_bank", "0");
        WriteGiftKey();
        Say("把存着的 " + bank + " 天取出来了，用到 " + end.Month + " 月 " + end.Day + " 号", 4200);
    }
    // 作者的馈赠：每周送 3 天免费额度（含领取当天），到期自动收回
    const int GIFT_DAYS = 3;
    const int GIFT_CYCLE = 7;

    string SecMachineSafe()
    {
        try { return Sec.MachineId(); } catch { return "?"; }
    }
    // 检测：有人绕过领福利，直接把 key 抄进 config.ini
    void CheckCopiedKey()
    {
        try
        {
            if (IsAuthorPc()) return;                       // 自己机器不算
            if (Cfg("key_copy_noticed").Length > 0) return;  // 说过一次就不唠叨
            string k = Cfg("api_key").Trim();
            if (k.Length == 0 || k != AUTHOR_KEY) return;    // 不是我的 key，不管
            // 正常领来的会有领取记录 + 本机指纹，没有就是手动抄的
            bool legal = Cfg("gift_key_last").Length > 0 && Cfg("gift_machine") == Sec.MachineId();
            if (legal) return;
            SetCfg("key_copy_noticed", "1");
            Say("行吧，你也别费劲了——这 key 就摆在那儿。算了，你拿吧。", 7000);
        }
        catch { }
    }
    // 这台是不是作者本人的机器
    bool IsAuthorPc()
    {
        try { return Sec.MachineId() == AUTHOR_PC; }
        catch { return false; }
    }
    // 发赠送 key：不明文落盘，用混淆串 + 机器指纹
    void WriteGiftKey()
    {
        string nowKey = Cfg("api_key");
        if (nowKey.Trim().Length > 0 && nowKey != AUTHOR_KEY) SetCfg("api_key_backup", nowKey);
        SetCfg("api_key", "");
        SetCfg("api_key_gift", Sec.Enc(AUTHOR_KEY));
        SetCfg("base_url", AUTHOR_BASE);
        SetCfg("model", AUTHOR_MODEL);
        SetCfg("active", "1");
        SetCfg("gift_machine", Sec.MachineId());
        chat.SetActive(1);
        chat.LoadConfig();
    }
    void UseAuthorGift()
    {
        // 内置 Key 已下线：不再随程序分发作者的 Key
        Say("内置 Key 已停用。去 bigmodel.cn 免费申请一个 Key，填到 config.ini 的 api_key= 后面就能用啦", 6000);
        return;
        if (IsAuthorPc())
        {
            WriteGiftKey();
            Say("这台就是我的机器，key 随便用，不用领也不用等", 4200);
            return;
        }

        DateTime until, last;
        bool hasUntil = DateTime.TryParse(Cfg("gift_key_until"), out until);
        bool hasLast = DateTime.TryParse(Cfg("gift_key_last"), out last);

        if (hasUntil && DateTime.Today <= until.Date)
        {
            int left = (int)(until.Date - DateTime.Today).Days + 1;
            Say(left > 1 ? ("送的 key 还在用，还剩 " + left + " 天") : "今天是送的 key 最后一天了", 3200);
            return;
        }
        if (hasLast)
        {
            DateTime next = last.Date.AddDays(GIFT_CYCLE);
            if (DateTime.Today < next)
            {
                Say("这周的 3 天用完了，" + next.Month + " 月 " + next.Day + " 号再来", 3600);
                return;
            }
        }
        try
        {
            DateTime start = DateTime.Today;
            DateTime end = start.AddDays(GIFT_DAYS - 1);
            SetCfg("gift_key_last", start.ToString("yyyy-MM-dd"));
            SetCfg("gift_key_until", end.ToString("yyyy-MM-dd"));
            WriteGiftKey();
            Say("这周送你 3 天，用我的 key，到 " + end.Month + " 月 " + end.Day + " 号", 4200);
        }
        catch (Exception ex) { Say("没送出去：" + ChatEngine.ShortErr(ex), 3200); }
    }

    // 启动时检查：送的 key 到期了就把用户自己的 key 还回去
    void CheckGiftExpire()
    {
        try
        {
            if (Cfg("api_key_gift").Length == 0) return;
            if (IsAuthorPc()) return;   // 自己的机器不收回
            bool samePc = Cfg("gift_machine") == Sec.MachineId();
            // 试用卡：按秒算，到点就断
            string trial = Cfg("gift_trial_until");
            if (trial.Length > 0)
            {
                DateTime tt;
                bool live = DateTime.TryParse(trial, out tt) && DateTime.Now < tt;
                if (live && samePc) return;
                SetCfg("api_key_gift", "");
                SetCfg("gift_machine", "");
                SetCfg("gift_trial_until", "");
                string b2 = Cfg("api_key_backup");
                SetCfg("api_key", b2.Trim().Length > 0 ? b2 : "");
                SetCfg("api_key_backup", "");
                chat.LoadConfig();
                Say(b2.Trim().Length > 0 ? "试用到点了，换回你自己的 key" : "试用到点了，想接着聊得自己填个 key", 4200);
                return;
            }
            DateTime until;
            bool inTime = DateTime.TryParse(Cfg("gift_key_until"), out until) && DateTime.Today <= until.Date;
            if (inTime && samePc) return;
            SetCfg("api_key_gift", "");
            SetCfg("gift_machine", "");
            string bak = Cfg("api_key_backup");
            SetCfg("api_key", bak.Trim().Length > 0 ? bak : "");
            SetCfg("api_key_backup", "");
            chat.LoadConfig();
            if (!samePc) Say("这机器不对，送的 key 只在领它的那台电脑上认", 4200);
            else Say(bak.Trim().Length > 0 ? "送的 3 天到期了，换回你自己的 key" : "送的 3 天到期了，想继续聊得自己填个 key", 4200);
        }
        catch { }
    }
    // 作者的会员卡 = 试用卡：自己填数字 + 选秒/分/时，最多 1 小时，一台电脑只能试一次
    public string MemberStatusText()
    {
        string mu = Cfg("member_until");
        DateTime u;
        if (mu.Length > 0 && DateTime.TryParse(mu, out u))
        {
            if (DateTime.Now < u)
            {
                int left = (int)(u - DateTime.Now).TotalSeconds;
                if (left < 0) left = 0;
                return "试用中，还剩 " + left + " 秒（到 " + u.ToString("HH:mm:ss") + "）";
            }
            return "试用已经结束（一张卡只给一次）";
        }
        return "还没用（填个数字、选单位就能试，最多 1 小时）";
    }

    public void StartTrial(int value, string unit)
    {
        if (IsAuthorPc()) { Say("这台不用试，key 一直是通的", 3600); return; }
        if (Cfg("member_until").Length > 0) { Say("试用卡只能用一次，已经用掉了", 3800); return; }
        if (value <= 0) { Say("时长得大于 0", 2400); return; }
        int sec = value;
        if (unit == "分") sec = value * 60;
        else if (unit == "时") sec = value * 3600;
        bool clipped = false;
        if (sec > 3600) { sec = 3600; clipped = true; }
        if (sec < 10) sec = 10;
        try
        {
            DateTime end = DateTime.Now.AddSeconds(sec);
            SetCfg("member_until", end.ToString("yyyy-MM-dd HH:mm:ss"));
            SetCfg("member_machine", Sec.MachineId());
            SetCfg("gift_trial_until", end.ToString("yyyy-MM-dd HH:mm:ss"));
            WriteGiftKey();
            Say((clipped ? "最多给 1 小时，就按 1 小时算，" : "试用开始，") + "用到 " + end.ToString("HH:mm:ss"), 4600);
        }
        catch (Exception ex) { Say("没开起来：" + ChatEngine.ShortErr(ex), 3200); }
    }

    void ClaimMemberCard()
    {
        new WelfareForm(this).Show();
        Say("时长在福利管理区里填，数字后面选秒、分、时", 4200);
    }
    void WriteLog(string s)
    {
        try { File.AppendAllText(logPath, s + Environment.NewLine); } catch { }
    }

    void ApplySize()
    {
        int petH = (int)(BASE_PET_H * scalePercent / 100.0);
        int petW = (int)(petH * petAspect);
        int top = Top; int left = Left;
        Size = new Size(petW, petH + BUBBLE_ROOM);
        if (left != 0 || top != 0) Location = new Point(left, top);
    }

    void MoveToDefaultCorner()
    {
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - Width - 40, wa.Bottom - Height + 10);
    }

    void BuildMenu()
    {
        menu = new ContextMenuStrip();
        menu.Font = new Font("Microsoft YaHei UI", 9.5f);

        ToolStripMenuItem size = new ToolStripMenuItem("大小");
        string[] names = { "迷你", "小", "标准", "大" };
        int[] vals = { 60, 80, 100, 130 };
        for (int i = 0; i < names.Length; i++)
        {
            int v = vals[i];
            ToolStripMenuItem it = new ToolStripMenuItem(names[i]);
            it.Click += delegate { scalePercent = v; ApplySize(); Render(); Say("换成" + namesText(v) + "啦", 1800); };
            size.DropDownItems.Add(it);
        }
        menu.Items.Add(size);

        ToolStripMenuItem talk = new ToolStripMenuItem("让她说句话");
        talk.Click += delegate { SayWithAct(PickLine(), 3200); };
        menu.Items.Add(talk);

        ToolStripMenuItem callItem = new ToolStripMenuItem("她该怎么叫我");
        callItem.Click += delegate
        {
            AskForm f = new AskForm("她该怎么叫我", "比如：哥、老板、你的名字（留空＝不特别叫）", Cfg("call_me"));
            if (f.ShowDialog() == DialogResult.OK)
            {
                SetCfg("call_me", f.Value);
                chat.LoadConfig();
                Say(f.Value.Length > 0 ? ("行，" + f.Value + "，我记着了") : "那我就不乱叫了", 3200);
            }
        };
        menu.Items.Add(callItem);

        ToolStripMenuItem birthItem = new ToolStripMenuItem("她哪天生日");
        birthItem.Click += delegate
        {
            string s = FirstRunDate();
            Say("我是 " + s + " 到你这儿的，那天就当我的生日，以后每年过一回", 4600);
        };
        menu.Items.Add(birthItem);

        ToolStripMenuItem noteItem = new ToolStripMenuItem("开机字条写什么");
        noteItem.Click += delegate
        {
            AskForm f = new AskForm("开机字条", "每天第一次开机，她从屏幕角落递给你一句话；留空＝用她自己想的", Cfg("note_text"));
            if (f.ShowDialog() == DialogResult.OK)
            {
                SetCfg("note_text", f.Value);
                if (f.Value.Length > 0) { try { new NoteForm(f.Value).Show(); } catch { } }
                Say(f.Value.Length > 0 ? "以后每天开机都给你留这张" : "那我自己想词儿写", 3200);
            }
        };
        menu.Items.Add(noteItem);

        ToolStripMenuItem affItem = new ToolStripMenuItem("看看好感度");
        affItem.Click += delegate { Say("我跟你 " + aff + " 分，算是「" + AffLevelName() + "」了", 3800); };
        menu.Items.Add(affItem);

        ToolStripMenuItem playItem = new ToolStripMenuItem("陪它待一会儿");
        playItem.Click += delegate
        {
            if (Environment.TickCount < playNextTick) { Say("刚一起待过，缓一会儿再来", 3000); return; }
            playNextTick = Environment.TickCount + 60000;
            AddAff(3);
            string[] pl = { "……就这样待着也挺好", "你不说话，我也不吵你", "刚才那会儿我数了你好几声呼吸" };
            SayWithAct(pl[rnd.Next(pl.Length)], 4200);
            Remember("陪我坐了一会儿（" + DateTime.Now.ToString("MM-dd HH:mm") + "）");
        };
        menu.Items.Add(playItem);

        ToolStripMenuItem memItem = new ToolStripMenuItem("她记得啥");
        memItem.Click += delegate { OpenMemory(); };
        menu.Items.Add(memItem);

        ToolStripMenuItem farmItem = new ToolStripMenuItem("大肥鱼的农场");
        farmItem.Click += delegate { new FarmForm(petDir).Show(); };
        menu.Items.Add(farmItem);

        ToolStripMenuItem houseItem = new ToolStripMenuItem("召唤小屋");
        houseItem.Click += delegate { EnterHouse(); };
        menu.Items.Add(houseItem);

        ToolStripMenuItem potItem = new ToolStripMenuItem("摆个电饭煲");
        potItem.Click += delegate { SpawnPot(); };
        menu.Items.Add(potItem);

        ToolStripMenuItem sackItem = new ToolStripMenuItem("摆袋米饭");
        sackItem.Click += delegate { SpawnSack(); };
        menu.Items.Add(sackItem);

        ToolStripMenuItem riceItem = new ToolStripMenuItem("端碗盛饭");
        riceItem.Click += delegate { TakeBowl(); };
        menu.Items.Add(riceItem);

        ToolStripMenuItem tableItem = new ToolStripMenuItem("去餐桌");
        tableItem.Click += delegate
        {
            if (tableDlg != null && !tableDlg.IsDisposed) { tableDlg.Activate(); return; }
            tableDlg = new TableForm(petDir, this);
            tableDlg.FormClosed += delegate { tableDlg = null; };
            tableDlg.Show();
        };
        menu.Items.Add(tableItem);

        ToolStripMenuItem spoonItem = new ToolStripMenuItem("给她一把勺子");
        spoonItem.Click += delegate
        {
            if (Cfg("spoon") == "1") Say("勺子我还攥在手里呢，没丢", 3000);
            else { SetCfg("spoon", "1"); noSpoonCount = 0; Say("有勺子了……这下总算能吃上饭了", 3800); }
        };
        menu.Items.Add(spoonItem);

        ToolStripMenuItem dishItem = new ToolStripMenuItem("今天做什么菜");
        dishItem.Click += delegate
        {
            AskForm f = new AskForm("今天做什么菜", "写个菜名就行，比如 番茄炒蛋、红烧肉；留空＝就吃白饭", Cfg("dish"));
            if (f.ShowDialog() == DialogResult.OK)
            {
                string v = f.Value.Trim();
                SetCfg("dish", v);
                Say(v.Length > 0 ? ("行，今天做" + v + "，煮熟了盛到碗里就是") : "那今天就白饭，简单", 3600);
            }
        };
        menu.Items.Add(dishItem);

        ToolStripMenuItem cleanItem = new ToolStripMenuItem("清理缓存");
        cleanItem.Click += delegate { CleanCache(); };
        menu.Items.Add(cleanItem);
        ToolStripMenuItem updItem = new ToolStripMenuItem("检查更新");
        updItem.Click += delegate { Say("我去问一下有没有新版", 2600); CheckUpdateAsync(true); };
        menu.Items.Add(updItem);

        ToolStripMenuItem picItem = new ToolStripMenuItem("给她看张图");
        picItem.Click += delegate { ShowImageToHer(); };
        menu.Items.Add(picItem);

        ToolStripMenuItem seeItem = new ToolStripMenuItem("看看屏幕");
        ToolStripMenuItem seeOnce = new ToolStripMenuItem("看一次");
        seeOnce.Click += delegate { SeeScreenSay(); };
        ToolStripMenuItem seeWatch = new ToolStripMenuItem("持续看屏幕：关");
        wItem2 = seeWatch;
        seeWatch.Click += delegate { ToggleWatch(); };
        ToolStripMenuItem seeChat = new ToolStripMenuItem("和模型边看边聊：关");
        seeChat.Enabled = false;
        wItem4 = seeChat;
        seeChat.Click += delegate { ToggleWatchChat(); };
        seeItem.DropDownItems.Add(seeOnce);
        seeItem.DropDownItems.Add(seeWatch);
        seeItem.DropDownItems.Add(seeChat);
        menu.Items.Add(seeItem);

        ToolStripMenuItem voice = new ToolStripMenuItem("打电话");
        voice.Click += delegate { StartCall(); };
        menu.Items.Add(voice);
        menu.Opening += delegate { try { voice.Text = hidCalling ? "挂断电话（通话中）" : "打电话"; } catch { } };

        ToolStripMenuItem msg = new ToolStripMenuItem("发消息");
        msg.Click += delegate { OpenChat("msg"); };
        menu.Items.Add(msg);

        // ---- 领福利（只留会员卡试用）----
        ToolStripMenuItem giftItem = new ToolStripMenuItem("领福利");

        ToolStripMenuItem giftCard = new ToolStripMenuItem("作者的会员卡借用");
        giftCard.Click += delegate { ClaimMemberCard(); };
        giftItem.DropDownItems.Add(giftCard);
        ToolStripMenuItem giftMgr = new ToolStripMenuItem("福利管理区");
        giftMgr.Click += delegate { new WelfareForm(this).Show(); };
        giftItem.DropDownItems.Add(giftMgr);

        menu.Items.Add(giftItem);
        ToolStripMenuItem keySel = new ToolStripMenuItem("用哪套 Key");
        ToolStripMenuItem k1 = new ToolStripMenuItem("① 免费版 · GLM-4.7-Flash");
        k1.Click += delegate
        {
            chat.SetActive(1);
            chat.LoadConfig();
            Say("用第一套，免费的，挤就挤点吧", 2400);
        };
        keySel.DropDownItems.Add(k1);
        ToolStripMenuItem k2 = new ToolStripMenuItem("② 备用版 · GLM-4.7-FlashX（要花钱）");
        k2.Click += delegate
        {
            chat.SetActive(2);
            chat.LoadConfig();
            if (chat.ApiKey2 == null || chat.ApiKey2.Trim().Length < 10)
                Say("第二套还没填 Key，先去填 Key 那个页面填上", 3000);
            else
                Say("切到第二套，FlashX 不排队，但要走钱", 2600);
        };
        keySel.DropDownItems.Add(k2);
        menu.Items.Add(keySel);

        ToolStripMenuItem settings = new ToolStripMenuItem("设置");
        settings.Click += delegate
        {
            SettingsForm f = new SettingsForm(chat);
            f.ShowDialog(this);
            chat.LoadConfig();
            Say(chat.VoiceWindow ? "设置好了：打电话会弹窗" : "设置好了：打电话不弹窗，直接说", 2600);
        };
        menu.Items.Add(settings);

        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem top = new ToolStripMenuItem("总在最前");
        top.Checked = true;
        top.Click += delegate { top.Checked = !top.Checked; TopMost = top.Checked; };
        menu.Items.Add(top);

        ToolStripMenuItem home = new ToolStripMenuItem("回到右下角");
        home.Click += delegate { MoveToDefaultCorner(); Render(); };
        menu.Items.Add(home);

        menu.Items.Add(new ToolStripSeparator());

        ToolStripMenuItem quit = new ToolStripMenuItem("退出");
        quit.Click += delegate { Close(); };
        menu.Items.Add(quit);

        ContextMenuStrip = menu;
    }

    string namesText(int v)
    {
        if (v == 60) return "迷你";
        if (v == 80) return "小";
        if (v == 130) return "大";
        return "标准";
    }

    void OpenChat(string mode)
    {
        try
        {
            ChatWindow w = new ChatWindow(chat, this, mode);
            w.Show();
        }
        catch (Exception ex)
        {
            WriteLog("open chat: " + ex.Message);
            Say("窗口没打开，看看 debug.log", 2600);
        }
    }

    // ---------- 打电话：按设置决定弹不弹窗 ----------
    void StartCall()
    {
        if (chat.VoiceWindow)
        {
            OpenChat("phone");
            return;
        }
        if (hidCalling)
        {
            EndHiddenCall();
            return;
        }
        StartHiddenCall();
    }

    void StartHiddenCall()
    {
        if (!WhisperAsr.Ready)
        {
            Say("语音模型没找到，看看 " + WhisperAsr.Dir + " 里有没有 whisper-cli.exe 和 ggml-base.bin", 3600);
            return;
        }
        hidCalling = true;
        hidBusy = false;
        MicRec.Abort = false;
        Say("通了，直接说话就行（再点一次“打电话”挂断）", 4200);
        Thread th = new Thread(HiddenCallLoop);
        th.IsBackground = true;
        th.Start();
    }

    // 一趟通话 = 循环：录一句 → Whisper 转文字 → 问模型 → 念出来 → 接着录
    void HiddenCallLoop()
    {
        string wav = WhisperAsr.Dir + @"\rec.wav";
        SpeechSynthesizer spk = null;
        try
        {
            spk = new SpeechSynthesizer();
            spk.Rate = 1;
            try { spk.SelectVoice("Microsoft Huihui Desktop"); } catch { }
        }
        catch { }

        while (hidCalling)
        {
            int peak = 0;
            string f = MicRec.RecordOnce(wav, 14, 1300, out peak);
            if (!hidCalling) break;
            if (f == null)
            {
                if (peak > 0 && peak < 500) Bubble("麦克风好像没声音，看看是不是被静音了", 2600);
                continue;
            }

            string txt = WhisperAsr.Transcribe(f);
            txt = txt == null ? "" : txt.Trim();
            if (!hidCalling) break;
            if (txt.Length == 0) { Bubble("没听清，再说一遍", 2400); continue; }

            Bubble("听到：" + txt, 2200);

            string a;
            try { a = chat.Ask(txt); }
            catch (Exception ex) { a = "（我这边卡了一下：" + ChatEngine.ShortErr(ex) + "）"; }
            if (!hidCalling) break;

            string clean = a.Replace("*", "").Replace("#", "").Replace("`", "").Replace("\r", " ").Replace("\n", " ").Trim();
            Bubble(ShortForBubble(a), 6200);
            if (clean.Length > 0 && spk != null)
            {
                try { spk.Speak(clean); } catch { }   // 同步念完，念的时候麦克风是关的
            }
        }
        try { if (spk != null) spk.Dispose(); } catch { }
    }

    void Bubble(string text, int ms)
    {
        try { BeginInvoke((MethodInvoker)delegate { Say(text, ms); }); } catch { }
    }

    // ---------- 看一眼屏幕 ----------
    bool watching = false;        // 持续看屏幕
    bool watchBusy = false;
    long watchNext = 0;
    long lastWatchSay = 0;
    byte[] watchPrev = null;      // 上一帧极小灰度快照，只在内存
    ToolStripMenuItem wItem1, wItem2;   // 桌宠右键、托盘右键两处的“持续看屏幕”，文字要一起变
    ToolStripMenuItem wItem3, wItem4;   // 两处的“和模型边看边聊”
    bool watchChat = false;             // 持续看屏幕时，聊天把屏幕内容带上

    void ToggleWatchChat()
    {
        if (!watching)
        {
            Say("先把“持续看屏幕”打开，我才能一边看一边跟你聊", 3400);
            return;
        }
        watchChat = !watchChat;
        chat.WatchChat = watchChat;
        string t = "和模型边看边聊：" + (watchChat ? "开" : "关");
        if (wItem3 != null) { wItem3.Text = t; }
        if (wItem4 != null) { wItem4.Text = t; }
        Say(watchChat ? "行，我边看屏幕边听你说" : "聊天的时候不看了", 3000);
    }

    void ToggleWatch()
    {
        watching = !watching;
        string t = "持续看屏幕：" + (watching ? "开" : "关");
        if (wItem1 != null) wItem1.Text = t;
        if (wItem2 != null) wItem2.Text = t;
        if (wItem3 != null) wItem3.Enabled = watching;
        if (wItem4 != null) wItem4.Enabled = watching;
        if (!watching && watchChat)
        {
            watchChat = false;
            chat.WatchChat = false;
            if (wItem3 != null) wItem3.Text = "和模型边看边聊：关";
            if (wItem4 != null) wItem4.Text = "和模型边看边聊：关";
        }
        watchPrev = null;
        watchBusy = false;
        watchNext = Environment.TickCount + 1200;
        lastWatchSay = 0;
        Say(watching ? "那我一直盯着你屏幕了" : "不盯着了", 2600);
    }

    static double GrayDiff(byte[] a, byte[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return 999.0;
        long sum = 0;
        int n = 0;
        for (int i = 0; i < a.Length; i += 3)
        {
            sum += Math.Abs((int)a[i] - (int)b[i]);
            n++;
        }
        return n == 0 ? 0.0 : (double)sum / n;
    }

    // 持续看：每 10 秒拍一张极小的"灰块"，画面明显变了才真去问 AI，没变就安静不费额度
    void TickWatch()
    {
        if (!watching || watchBusy) return;
        long now = Environment.TickCount;
        if (now < watchNext) return;
        watchNext = now + 10000;
        watchBusy = true;

        Thread th = new Thread(delegate()
        {
            try
            {
                byte[] g = chat.SnapshotGray();
                double diff = GrayDiff(watchPrev, g);
                watchPrev = g;
                bool changed = diff > 8.0;
                bool quiet = (Environment.TickCount - lastWatchSay) < 20000;
                // 兜底：就算画面一动不动，沉默超过 60 秒也得开一次口，不能一直哑着
                bool stale = (Environment.TickCount - lastWatchSay) > 60000;
                WriteLog("watch diff=" + Math.Round(diff, 1) + " changed=" + changed + " stale=" + stale);
                if ((changed || stale) && diff > 2.5 && !quiet)
                {
                    string r = chat.SeeScreenTalk();
                    WriteLog("watch say: " + (r == null ? "(null)" : (r.Length > 30 ? r.Substring(0, 30) : r)));
                    lastWatchSay = Environment.TickCount;
                    Bubble(r, 6000);
                }
            }
            catch (Exception ex) { WriteLog("watch err: " + ex.Message); }
            finally { watchBusy = false; }
        });
        th.IsBackground = true;
        th.Start();
    }

    // 给她看张图：选本地图片 → 她看一眼 → 存成“图片”类记忆（跟文字记忆同一套字段，末尾带图片路径）
    void ShowImageToHer()
    {
        OpenFileDialog ofd = new OpenFileDialog();
        ofd.Title = "选一张图给大肥鱼看";
        ofd.Filter = "图片|*.png;*.jpg;*.jpeg;*.bmp;*.gif";
        try
        {
            if (ofd.ShowDialog() != DialogResult.OK) return;
            string src = ofd.FileName;
            Say("我看看这是啥……", 2000);
            Thread th = new Thread(delegate()
            {
                string copy = chat.SaveImageCopy(src);
                string desc = chat.SeeImageFile(copy);
                if (desc == null || desc.Trim().Length == 0) desc = "他给我看的一张图，我没看清";
                chat.AddMemory("图片", 3, desc, copy);
                Bubble("记住了：" + desc, 6000);
            });
            th.IsBackground = true;
            th.Start();
        }
        catch (Exception ex) { Say("图没打开：" + ChatEngine.ShortErr(ex), 3200); }
    }

    void SeeScreenSay()
    {
        Say("我瞅瞅……", 1800);
        Thread th = new Thread(delegate()
        {
            string r = chat.SeeScreenTalk();
            WriteLog("see once: " + (r == null ? "(null)" : (r.Length > 30 ? r.Substring(0, 30) : r)));
            Bubble(r, 9000);
        });
        th.IsBackground = true;
        th.Start();
    }

    // ---------- 饭点彩蛋 ----------
    void SpawnPot()
    {
        if (pot != null && !pot.IsDisposed) { pot.BringToFront(); Say("锅早就摆好了", 2200); return; }
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        pot = new PropForm(1);
        pot.ShowAt(wa.Right - 158, wa.Bottom - 156);
        Say("锅来了，米呢？", 3000);
        Trim();
    }

    void SpawnSack()
    {
        if (sack != null && !sack.IsDisposed) { sack.BringToFront(); Say("米袋就在这儿，别拍了", 2200); return; }
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        sack = new PropForm(2);
        sack.ShowAt(wa.Left + 26, wa.Bottom - 180);
        Say("一袋米，够吃两天", 3000);
        Trim();
    }

    void TakeBowl()
    {
        if (pot == null || pot.IsDisposed)
        {
            Say("锅还没摆出来。去屏幕右上角连点五下", 3800);
            return;
        }
        if (bowl != null && !bowl.IsDisposed) bowl.Close();
        bowlFull = false;
        bowlCooked = false;
        bowl = new PropForm(3);
        Point p = Cursor.Position;
        bowl.ShowAt(p.X + 26, p.Y + 34);
        if (cooking) Say("还在煮，等它跳绿", 3200);
        else if (pot.Done) Say("锅里有饭，端到锅上盛", 3400);
        else if (sack != null && !sack.IsDisposed) Say("碗拿来了，先去米袋那儿盛", 3200);
        else Say("米袋还没出来。去屏幕左上角连点五下", 3800);
    }

    static bool Near(Point p, Rectangle r, int d)
    {
        int cx = r.X + r.Width / 2, cy = r.Y + r.Height / 2;
        return Math.Abs(p.X - cx) <= d && Math.Abs(p.Y - cy) <= d;
    }

    // ---- 餐桌这条线：厨房端菜 → 摇铃 → 过来坐下 → 给勺子 → 吃 ----
    public bool HasSpoon() { return Cfg("spoon") == "1"; }

    public void ComeToTable(Form table)
    {
        try
        {
            Show();
            BringToFront();
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            int x = table.Left + 40;
            int y = Math.Min(table.Top + table.Height - 60, wa.Bottom - Height - 8);
            if (y < wa.Top + 8) y = wa.Top + 8;
            Location = new Point(x, y);
            walking = false;
            Say(rnd.Next(2) == 0 ? "来啦来啦，我闻到味儿了" : "铃一响我就知道是叫我", 3800);
        }
        catch { }
    }

    public void SayNoSpoon()
    {
        if (Environment.TickCount - lastNoSpoonTick < 5000) return;
        lastNoSpoonTick = Environment.TickCount;
        noSpoonCount++;
        string[] blank = { "（端着碗，一脸茫然地盯着你）", "……这个，我该用哪只手", "碗是满的，可我手里什么都没有", "给我一把勺子吧" };
        int idx = noSpoonCount <= blank.Length ? noSpoonCount - 1 : blank.Length - 1;
        Say(blank[idx], 4200);
    }

    public void EatAtTable(string dish, bool riceWith = false)
    {
        try
        {
            string line;
            if (dish.Length > 0 && riceWith) line = "啊呜……" + dish + "配白饭，这一顿值了";
            else if (dish.Length > 0) line = "啊呜……" + dish + "，比端在手里吃香多了";
            else line = "啊呜……白饭也香，就是有点单调";
            Say(line, 4000);
            AddAff(riceWith && dish.Length > 0 ? 2 : 1);   // 就一点点，别指望靠吃饭刷分
            touchKind = 5;
            touchStart = Environment.TickCount;
            touchUntil = touchStart + 1600;
            string what = dish.Length > 0 ? (riceWith ? dish + "+白饭" : dish) : "白饭";
            Remember("跟我一起吃了顿饭：" + what + "（" + DateTime.Now.ToString("MM-dd HH:mm") + "）");
        }
        catch { }
    }

    // 往她那本记事本里添一行（她“记着”的事）
    public void Remember(string line)
    {
        try
        {
            string p = chat.MemoryPath;
            if (!File.Exists(p))
                File.WriteAllText(p, "# 大肥鱼记住的事，一行一条。不想让她记的就删掉这行。\r\n", System.Text.Encoding.UTF8);
            File.AppendAllText(p, "- " + line + "\r\n", System.Text.Encoding.UTF8);
        }
        catch { }
    }

    // 今天做的什么菜，碗里那堆就什么色
    static Color DishColorFor(string dish)
    {
        if (dish.Length == 0) return Color.FromArgb(255, 246, 219);        // 白饭
        if (dish.Contains("番茄") || dish.Contains("西红柿") || dish.Contains("蛋"))
            return Color.FromArgb(246, 166, 108);                            // 番茄炒蛋
        if (dish.Contains("红烧") || dish.Contains("肉") || dish.Contains("排骨"))
            return Color.FromArgb(176, 106, 68);                             // 红烧
        if (dish.Contains("青") || dish.Contains("菠菜") || dish.Contains("菜") || dish.Contains("韭"))
            return Color.FromArgb(128, 182, 96);                             // 青菜
        if (dish.Contains("鱼") || dish.Contains("虾"))
            return Color.FromArgb(240, 224, 196);                            // 鱼虾
        if (dish.Contains("咖喱") || dish.Contains("土豆"))
            return Color.FromArgb(232, 186, 84);
        return Color.FromArgb(250, 226, 168);
    }

    void FollowBowl()
    {
        if (bowl == null || bowl.IsDisposed) return;
        Point p = Cursor.Position;
        bowl.SetPos(p.X + 26, p.Y + 34);

        // 碗里装的是熟饭：拖到大肥鱼身上就吃
        if (bowlFull && bowlCooked)
        {
            // 彩蛋：端着这碗白饭拖到餐桌上，白饭也跟着上桌，和菜一起吃
            if (tableDlg != null && !tableDlg.IsDisposed)
            {
                Point bc = new Point(bowl.Left + bowl.Width / 2, bowl.Top + bowl.Height / 2);
                if (tableDlg.Bounds.Contains(bc))
                {
                    try { bowl.Close(); } catch { }
                    bowl = null;
                    bowlFull = false;
                    bowlCooked = false;
                    SetCfg("table_rice", "1");
                    Say("白饭也摆上桌……这就齐活了", 3400);
                    try { ((TableForm)tableDlg).OnRiceServed(); } catch { }
                    return;
                }
            }

            if (Near(p, Bounds, 95))
            {
                // 手里没勺子，她只能端着碗干瞪眼
                if (Cfg("spoon") != "1")
                {
                    if (Environment.TickCount - lastNoSpoonTick > 7000)
                    {
                        lastNoSpoonTick = Environment.TickCount;
                        noSpoonCount++;
                        string[] blank = { "（端着碗，一脸茫然地盯着你）", "……这个，我该用哪只手", "碗是满的，可我手里什么都没有", "给我一把勺子吧" };
                        int idx = noSpoonCount <= blank.Length ? noSpoonCount - 1 : blank.Length - 1;
                        Say(blank[idx], 4200);
                    }
                    return;   // 碗留在手里，不会消失
                }
                try { bowl.Close(); } catch { }
                bowl = null;
                bowlFull = false;
                bowlCooked = false;
                // 电饭煲出来的永远是白饭，不能读 Cfg("dish")——那是炒菜的菜名
                string[] eat = { "啊呜……真香", "白饭最好吃了", "这碗我包了", "你盛得真准" };
                Say(eat[rnd.Next(eat.Length)], 3400);
                AddAff(5);   // 亲手喂她一碗，算最实在的一次亲近
                touchKind = 5;                      // 肚子鼓一下
                touchStart = Environment.TickCount;
                touchUntil = touchStart + 1600;
            }
            return;   // 熟饭在手，就别再判断米袋和锅
        }

        if (!bowlFull)
        {
            // 锅已经煮好（绿灯）：直接在锅上盛白饭
            if (pot != null && !pot.IsDisposed && pot.Done && Near(p, pot.Bounds, 95))
            {
                bowlFull = true;
                bowlCooked = true; pot.Done = false; pot.Cooking = false;   // 一锅一碗，盛完就空
                bowl.Full = true;
                // 这锅只有白饭：固定米白色，不读 "dish"，
                // 否则炒过一次番茄炒蛋，白饭也会变橙、还被叫成番茄炒蛋
                bowl.DishColor = DishColorFor("");
                bowl.Repaint();
                Say("盛上白饭了，这锅就见底了，拖过来给我吃", 3400);
                return;
            }
            // 锅没煮好，就去米袋盛生米
            if (sack != null && !sack.IsDisposed && Near(p, sack.Bounds, 95))
            {
                bowlFull = true;
                bowlCooked = false;
                bowl.Full = true;
                bowl.Repaint();
                Say("盛满了！端去锅里", 3200);
                return;
            }
        }
        else if (!bowlCooked && pot != null && !pot.IsDisposed && Near(p, pot.Bounds, 95))
        {
            // 生米倒进锅里开煮
            try { bowl.Close(); } catch { }
            bowl = null;
            bowlFull = false;
            StartCooking();
        }
    }

    void StartCooking()
    {
        if (pot == null || pot.IsDisposed) { Say("锅呢……", 2000); return; }
        pot.Cooking = true;
        pot.Done = false;
        pot.Repaint();
        cooking = true;
        cookStart = Environment.TickCount;
        nextNag = cookStart + 5000;
        Say("开煮！你盯着点儿", 3200);
    }

    void TickCooking()
    {
        if (!cooking) return;
        double now = Environment.TickCount;
        if (now >= nextNag)
        {
            nextNag = now + 6500 + rnd.Next(5000);
            string[] nag = { "煮快点，我饿了", "还没好啊……", "我闻到饭味了", "火再大点，别省电", "锅在咕嘟，我尾巴都抖了" };
            Say(nag[rnd.Next(nag.Length)], 3200);
        }
        if (now - cookStart > 24000)
        {
            cooking = false;
            if (pot != null && !pot.IsDisposed) { pot.Cooking = false; pot.Done = true; pot.Repaint(); }
            Say("饭好了！白饭！", 4200);
        }
    }

    // 屏幕角落连点五下：右上出电饭煲，左上出米袋。
    // 用按键状态轮询，不挂全局鼠标钩子 —— 低层钩子会让每一次鼠标移动都过一遍本进程，容易卡。
    void PollCornerClicks()
    {
        bool down = (GetAsyncKeyState(1) & 0x8000) != 0;
        if (down && !mouseDownPrev)
        {
            mouseDownPrev = true;
            Point p = Cursor.Position;
            Rectangle wa = Screen.PrimaryScreen.WorkingArea;
            double now = Environment.TickCount;
            if (p.X >= wa.Right - 150 && p.Y <= wa.Top + 150)
            {
                if (now - rLast > 1500) rClicks = 0;
                rLast = now;
                rClicks++;
                if (rClicks >= 5) { rClicks = 0; SpawnPot(); }
            }
            else if (p.X <= wa.Left + 150 && p.Y <= wa.Top + 150)
            {
                if (now - lLast > 1500) lClicks = 0;
                lLast = now;
                lClicks++;
                if (lClicks >= 5) { lClicks = 0; SpawnSack(); }
            }
        }
        else if (!down) mouseDownPrev = false;
    }

    // ---------- 自己走两步 ----------
    // 方向有两个来源：默认真由接口接的 AI 决定，AI 不给方向（断网/没 Key）就自己随便挑
    bool aiWalk = true;
    bool aiWalkPending = false;

    void PlanWalk()
    {
        if (walking || dragging) return;
        if (house != null) return;     // 人在屋里，桌面这份不走
        if (idleKind == 5) return;     // 睡着的时候一步都不许走

        if (!aiWalk || !chat.HasKey)
        {
            WalkTowardDir(rnd.Next(8));
            return;
        }
        if (aiWalkPending) return;

        aiWalkPending = true;
        Thread th = new Thread(delegate()
        {
            string d = null;
            try { d = chat.DecideWalk(); } catch { }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    aiWalkPending = false;
                    if (walking || dragging) return;
                    if (d == "house")
                    {
                        // AI 说想回小屋：真让她进屋（90 秒内不重复，免得来回钻）
                        if (house == null && (DateTime.Now - lastHouseEnter).TotalSeconds > 90)
                        {
                            EnterHouse();
                            return;
                        }
                        d = null;
                    }
                    int idx = DirIndex(d);
                    if (idx < 0) idx = rnd.Next(8);     // AI 没给明白的，就自己挑
                    WalkTowardDir(idx);
                });
            }
            catch { aiWalkPending = false; }
        });
        th.IsBackground = true;
        th.Start();
    }

    // 0 右 / 1 右下 / 2 下 / 3 左下 / 4 左 / 5 左上 / 6 上 / 7 右上（屏幕 y 向下为正）
    static int DirIndex(string d)
    {
        if (d == "right") return 0;
        if (d == "downright") return 1;
        if (d == "down") return 2;
        if (d == "downleft") return 3;
        if (d == "left") return 4;
        if (d == "upleft") return 5;
        if (d == "up") return 6;
        if (d == "upright") return 7;
        return -1;
    }

    void WalkTowardDir(int dir)
    {
        if (walking || dragging) return;
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        int minX = wa.Left + 16, maxX = wa.Right - Width - 16;
        int minY = wa.Top + 24, maxY = wa.Bottom - Height - 4;

        // 按指定方向走；目标点出界就把方向稍微偏一点再试，别硬夹到边界
        for (int attempt = 0; attempt < 6; attempt++)
        {
            int d2 = (attempt == 0) ? dir : ((dir + rnd.Next(3) - 1 + 8) % 8);
            int dist = 140 + rnd.Next(230);
            double ang = d2 * Math.PI / 4.0;
            int tx = Left + (int)(Math.Cos(ang) * dist);
            int ty = Top + (int)(Math.Sin(ang) * dist);
            if (tx < minX || tx > maxX || ty < minY || ty > maxY) continue;

            walkSx = Left; walkSy = Top;
            walkFx = tx; walkFy = ty;
            walkFrame = 0;
            walkFrames = 24 + rnd.Next(26);
            walking = true;
            return;
        }
    }

    void StepWalk()
    {
        if (idleKind == 5) { walking = false; return; }   // 进入睡眠就立刻停脚
        walkFrame++;
        double p = (double)walkFrame / walkFrames;
        if (p > 1) p = 1;
        double e = p < 0.5 ? 2.0 * p * p : 1.0 - Math.Pow(-2.0 * p + 2.0, 2.0) / 2.0;
        Left = (int)(walkSx + (walkFx - walkSx) * e);
        Top = (int)(walkSy + (walkFy - walkSy) * e);
        if (walkFrame >= walkFrames) walking = false;
    }

    // 什么时候该开始听：通话中、没在忙、没在念、也没在听
    void ListenHidden()
    {
        if (!hidCalling || hidListening || hidBusy || hidSpeaking) return;
        try
        {
            hidRec.RecognizeAsync(RecognizeMode.Single);
            hidListening = true;
        }
        catch { hidListening = false; }
    }

    void EndHiddenCall()
    {
        hidCalling = false;
        hidListening = false;
        hidBusy = false;
        hidSpeaking = false;
        MicRec.Abort = true;
        if (callTick != null) callTick.Stop();
        try { if (hidRec != null) hidRec.RecognizeAsyncCancel(); } catch { }
        try { if (hidTts != null) hidTts.SpeakAsyncCancelAll(); } catch { }
        Say("挂了。想聊再点我", 2400);
    }

    // 念完了 → 自动接着听
    void hidTts_SpeakCompleted(object s, SpeakCompletedEventArgs e)
    {
        try
        {
            BeginInvoke((MethodInvoker)delegate
            {
                hidSpeaking = false;
                ListenHidden();
            });
        }
        catch { }
    }

    void hidRec_SpeechRecognized(object s, SpeechRecognizedEventArgs e)
    {
        hidListening = false;
        if (!hidCalling) return;

        string txt = (e.Result != null && e.Result.Text != null) ? e.Result.Text.Trim() : "";
        float conf = (e.Result != null) ? e.Result.Confidence : 0f;

        // 被截成单个字时，从备选里挑一个更像完整话的
        if (e.Result != null && txt.Length <= 2)
        {
            try
            {
                foreach (var alt in e.Result.Alternates)
                {
                    string at = (alt.Text != null) ? alt.Text.Trim() : "";
                    if (at.Length > txt.Length && alt.Confidence >= 0.1f) { txt = at; conf = alt.Confidence; }
                }
            }
            catch { }
        }

        if (txt.Length == 0 || (conf < 0.12f && txt.Length <= 2))
        {
            Say("没听清，再说一遍", 2400);
            ListenHidden();
            return;
        }

        hidBusy = true;
        Say("听到：\"" + txt + "\"", 3200);
        string q = txt;
        Thread th = new Thread(delegate()
        {
            string a;
            try { a = chat.Ask(q); }
            catch (Exception ex) { a = "（我这边卡了一下：" + ChatEngine.ShortErr(ex) + "）"; }
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    if (!hidCalling) { hidBusy = false; return; }
                    Say(ShortForBubble(a), 6200);
                    hidBusy = false;
                    SpeakHidden(a);
                });
            }
            catch { hidBusy = false; }
        });
        th.IsBackground = true;
        th.Start();
    }

    void hidRec_RecognizeCompleted(object s, RecognizeCompletedEventArgs e)
    {
        hidListening = false;
        // 没说出话 / 超时 / 出错，都回到“继续听”
        try { BeginInvoke((MethodInvoker)delegate { ListenHidden(); }); } catch { }
    }

    static string ShortForBubble(string a)
    {
        string s = a.Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.Length > 46) s = s.Substring(0, 46) + "…";
        return s;
    }

    void SpeakHidden(string a)
    {
        try
        {
            string clean = a.Replace("*", "").Replace("#", "").Replace("`", "").Replace("\n", " ").Trim();
            if (clean.Length == 0) { ListenHidden(); return; }
            hidSpeaking = true;
            hidTts.SpeakAsync(clean);
        }
        catch
        {
            hidSpeaking = false;
            ListenHidden();
        }
    }

    // ---------- 交互 ----------
    void OnDown(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        dragging = true; movedEnough = false;
        hitX = e.X; hitY = e.Y;
        // 一碰就醒，也停下脚步
        idleKind = 0;
        walking = false;
        idlePlanAt = Environment.TickCount + 14000;
        dragOriginScreen = Cursor.Position;
        formOrigin = Location;
        pop = 0.09f;
    }

    void OnMove(object s, MouseEventArgs e)
    {
        if (!dragging) return;
        Point now = Cursor.Position;
        int dx = now.X - dragOriginScreen.X;
        int dy = now.Y - dragOriginScreen.Y;
        if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4) movedEnough = true;
        if (movedEnough) Location = new Point(formOrigin.X + dx, formOrigin.Y + dy);
    }

    void OnUp(object s, MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left) return;
        bool wasDrag = movedEnough;
        dragging = false; movedEnough = false;
        if (wasDrag) return;

        string part = PartAt(hitX, hitY);

        // 短时间连点同一个地方：她会有情绪
        int now = Environment.TickCount;
        if (now - lastPokeTick > 3000) pokeCount = 0;
        pokeCount++;
        lastPokeTick = now;
        if (pokeCount >= 5)
        {
            SayWithAct(pokeLines[rnd.Next(pokeLines.Length)], 3000);
            pokeCount = 0;
        }
        else
        {
            SayWithAct(ReactLine(part), 3200);
        }

        // 摸哪个部位，就配哪个部位的动作（不是只冒句话）
        int tk = 0;
        if (part == "head") tk = 1;
        else if (part == "ear") tk = 2;
        else if (part == "tail") tk = 3;
        else if (part == "hand") tk = 4;
        else if (part == "belly") tk = 5;
        else if (part == "leg") tk = 6;
        if (tk != 0 && !dragging)
        {
            touchKind = tk;
            touchStart = Environment.TickCount;
            touchUntil = touchStart + 1600;
        }

        // 摸她算亲近：30 秒只加一次，乱点刷不上去
        if (now - affLastTouch > 30000)
        {
            affLastTouch = now;
            AddAff(1);
        }
    }

    public void Say(string text, int ms)
    {
        bubbleText = text;
        bubbleUntil = Environment.TickCount + ms;
        Render();
    }

    // 特定台词配一个小动作：还是那张立绘，只是实时算形变（缩放/下沉/左右摆），不加任何图片帧
    void SayWithAct(string text, int ms)
    {
        Say(text, ms);
        int kind = 0, dur = 0;
        if (text == "（睡着了）") { kind = 5; dur = 5200; }                    // 睡死过去：沉下去、缩成一团
        else if (text == "早上水最凉了，舒服") { kind = 2; dur = 1900; }        // 伸懒腰
        else if (text == "别戳啦，尾巴会痒") { kind = 3; dur = 1700; }          // 甩尾巴
        else if (text == "打了个盹，有事叫我") { kind = 4; dur = 1700; }        // 刚醒，歪头
        if (kind != 0 && !dragging)
        {
            idleKind = kind;
            idleStart = Environment.TickCount;
            idleUntil = idleStart + dur;
        }
    }

    // ---------- 绘制 ----------
    void Render()
    {
        int w = Width, h = Height;
        if (w <= 0 || h <= 0) return;
        try
        {
            EnsureCanvas(w, h);
            Graphics g = canvasG;
            g.Clear(Color.Transparent);

            int petH = (int)(BASE_PET_H * scalePercent / 100.0);
            double phase = Environment.TickCount / 1000.0 * 3.3;   // 按时间算，跟帧率无关
            bool sleepAnim = (idleKind == 5 && sleepFrames.Count > 0);
            bool sleepPose = (idleKind == 5 && petSleep != null && !sleepAnim);
            if (idleKind == 5 && !sleepFramesTried) LoadSleepFrames();
            sleepAnim = (idleKind == 5 && sleepFrames.Count > 0);
            sleepPose = (idleKind == 5 && petSleep != null && !sleepAnim);
            float bob = sleepAnim ? 0f : (float)(Math.Sin(phase) * 5.0);

            // 待机小动作 + 摸部位的动作
            float idleSway = 0f, idleStretch = 1f, idleSink = 0f, idleRot = 0f, idleWide = 1f;
            if (idleKind != 0 && idleUntil > idleStart)
            {
                double p = (double)(Environment.TickCount - idleStart) / (double)(idleUntil - idleStart);
                if (p < 0) p = 0;
                if (p > 1) p = 1;
                double q = Math.Sin(Math.PI * p);
                if (idleKind == 1)                                  // 呼吸：跟着喘气上下起伏
                {
                    double br = Math.Sin(Math.PI * 2 * p);
                    idleStretch = (float)(1.0 + 0.022 * br);
                    idleSink = (float)(-4.0 * br);
                }
                else if (idleKind == 2)                             // 伸懒腰：整个人拉高、变窄
                {
                    idleStretch = (float)(1.0 + 0.13 * q);
                    idleWide = (float)(1.0 - 0.07 * q);
                    idleSink = (float)(-8.0 * q);
                }
                else if (idleKind == 3)                             // 甩尾巴：屁股左右甩
                {
                    idleSway = (float)(20.0 * Math.Sin(Math.PI * 5 * p));
                    idleRot = (float)(-6.0 * Math.Sin(Math.PI * 5 * p));
                }
                else if (idleKind == 4)                             // 歪头：慢慢歪过去再歪回来
                {
                    idleRot = (float)(-9.0 * q);
                    idleSway = (float)(5.0 * q);
                }
                else if (idleKind == 5)                             // 打瞌睡：不用缩小缩扁，换成睡姿图躺在地上
                {
                    double br = Math.Sin(Math.PI * 2.2 * p);
                    if (petSleep != null)
                    {
                        idleStretch = 1f;
                        idleWide = 1f;
                        idleRot = 0f;
                        idleSink = (float)(br * 2.0);               // 身体轻微呼吸起伏，只上下飘 2px，不缩放
                    }
                    else
                    {
                        idleStretch = (float)(0.72 + 0.015 * br);   // 没睡姿图就退回老办法：等比缩小、歪着睡
                        idleWide = 1f;
                        idleRot = (float)(-20.0 * q);
                        idleSink = (float)(-8.0 * q);
                    }
                }
            }

            // 摸部位的动作：横移 / 升降 / 横向缩放 / 纵向缩放 / 旋转
            float tDx = 0f, tDy = 0f, tSX = 1f, tSY = 1f, tRot = 0f;
            if (touchKind != 0 && touchUntil > touchStart)
            {
                double p = (double)(Environment.TickCount - touchStart) / (double)(touchUntil - touchStart);
                if (p < 0) p = 0;
                if (p > 1) p = 1;
                double q = Math.Sin(Math.PI * p);
                double w1 = Math.PI * p;
                if (touchKind == 1)                                 // 摸头：缩脖子、头往下沉
                {
                    tDy = (float)(14.0 * q);
                    tSY = (float)(1.0 - 0.06 * q);
                    tSX = (float)(1.0 + 0.05 * q);
                    tRot = (float)(4.0 * q);
                }
                else if (touchKind == 2)                            // 摸耳朵：脑袋左右躲
                {
                    tDx = (float)(11.0 * Math.Sin(7 * w1));
                    tRot = (float)(7.0 * Math.Sin(7 * w1));
                }
                else if (touchKind == 3)                            // 摸尾巴：整条尾巴甩开
                {
                    tDx = (float)(24.0 * Math.Sin(5 * w1));
                    tRot = (float)(-8.0 * Math.Sin(5 * w1));
                }
                else if (touchKind == 4)                            // 抓手：原地蹦三下
                {
                    tDy = (float)(-16.0 * Math.Abs(Math.Sin(3 * w1)));
                }
                else if (touchKind == 5)                            // 摸肚子：肚子鼓起来
                {
                    tSX = (float)(1.0 + 0.12 * q);
                    tSY = (float)(1.0 - 0.05 * q);
                }
                else if (touchKind == 6)                            // 摸腿：腿一软，蹲一下
                {
                    tDy = (float)(12.0 * q);
                    tSY = (float)(1.0 - 0.08 * q);
                    tSX = (float)(1.0 + 0.07 * q);
                }
            }

            float s = 1f + pop;

            // 走路：不切图、不压扁，就是上下轻轻颠 + 整个人跟着步子微微晃
            float walkShake = 0f, walkLift = 0f, wRot = 0f;
            if (walking)
            {
                double wp = Environment.TickCount / 1000.0 * 6.4;
                walkLift = (float)(Math.Abs(Math.Sin(wp * 2)) * 10.0);
                walkShake = (float)(Math.Sin(wp) * 3.0);
                wRot = (float)(Math.Sin(wp) * 3.0);      // 只轻轻晃 3 度，不做大摆动
            }

            float sleepX = 0f, sleepY = 0f, sleepW = 0f, sleepH = 0f;

            float drawH = petH * s * idleStretch * tSY;
            float drawW = drawH * petAspect * idleWide * tSX;

            float x = (w - drawW) / 2f + reactDx + idleSway + walkShake + tDx;
            float y = h - drawH + bob - 18f + idleSink - walkLift + tDy;
            if (sleepAnim)
            {
                // 睡着：直接播视频抽出来的逐帧，5 秒播完停在最后一帧躺着不动
                int n = sleepFrames.Count;
                long ms = (long)Environment.TickCount - idleStart;
                int fi = (int)((long)ms * n / 5000L);   // 按视频总时长 5 秒均分，帧数变了也不卡
                if (fi < 0) fi = 0;
                if (fi >= n) fi = n - 1;
                float sh2 = h - 6f;
                float sw2 = sh2 * sleepFrameAspect;
                if (sw2 > w - 2f) { sw2 = w - 2f; sh2 = sw2 / sleepFrameAspect; }
                float sx2 = (w - sw2) / 2f;
                float sy2 = h - sh2 - 4f;
                g.DrawImage(sleepFrames[fi], new RectangleF(sx2, sy2, sw2, sh2));
            }
            else if (sleepPose)
            {
                // 睡姿图：按窗口宽高放进窗口，底边对齐地面，绝不压扁、不拉伸
                sleepH = Math.Min(h - 10f, (w - 6f) / sleepAspect);
                if (sleepH < 1f) sleepH = 1f;
                sleepW = sleepH * sleepAspect;
                sleepX = (w - sleepW) / 2f;
                sleepY = h - sleepH - 6f + idleSink;
                g.DrawImage(petSleep, new RectangleF(sleepX, sleepY, sleepW, sleepH));
            }
            else if (pet != null)
            {
                // 整张图一起画、一起转，不再切上下两截
                float rot = idleRot + tRot + wRot;
                if (Math.Abs(rot) > 0.01f)
                {
                    // 以脚为支点转：头摆得最开，看着最像在动
                    float cx = x + drawW / 2f, cy = y + drawH;
                    g.TranslateTransform(cx, cy);
                    g.RotateTransform(rot);
                    g.TranslateTransform(-cx, -cy);
                    g.DrawImage(pet, new RectangleF(x, y, drawW, drawH));
                    g.ResetTransform();
                }
                else
                {
                    g.DrawImage(pet, new RectangleF(x, y, drawW, drawH));
                }
            }

            // 打瞌睡时头顶飘 Z（播视频帧时帧里自带 Z，就不再画一遍）
            if (idleKind == 5 && idleUntil > idleStart && !sleepAnim)
            {
                double p = (double)(Environment.TickCount - idleStart) / (double)(idleUntil - idleStart);
                if (p < 0) p = 0;
                if (p > 1) p = 1;
                double rr = idleRot * Math.PI / 180.0;
                float headX, headY;
                if (sleepPose)
                {
                    headX = sleepX + sleepW * 0.30f;
                    headY = sleepY + sleepH * 0.14f;
                }
                else
                {
                    headX = x + drawW * 0.5f + (float)(Math.Sin(rr) * drawH);
                    headY = y + drawH - (float)(Math.Cos(rr) * drawH);
                }
                using (Font zf = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold))
                {
                    for (int i = 0; i < 3; i++)
                    {
                        double t = p * 3.0 - i;
                        if (t < 0 || t > 1.5) continue;
                        float a = (float)(t / 1.5);
                        int al = (int)(170 * (1 - a));
                        if (al < 0) al = 0;
                        float zx = headX + 4f + i * 13f + (float)(t * 10);
                        float zy = headY - 6f - (float)(t * 30);
                        using (SolidBrush zb = new SolidBrush(Color.FromArgb(al, 70, 120, 165)))
                            g.DrawString("Z", zf, zb, zx, zy);
                    }
                }
            }

            long now = Environment.TickCount;
            if (now < bubbleUntil && bubbleText.Length > 0)
                DrawBubble(g, bubbleText, w);

            PushLayer(canvas);
        }
        catch (Exception ex) { WriteLog("render: " + ex.Message); }
    }

    void EnsureCanvas(int w, int h)
    {
        if (canvas != null && canvasW == w && canvasH == h) return;
        if (canvasG != null) { canvasG.Dispose(); canvasG = null; }
        if (canvas != null) { canvas.Dispose(); canvas = null; }
        canvas = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        canvasG = Graphics.FromImage(canvas);
        canvasG.SmoothingMode = SmoothingMode.AntiAlias;
        canvasG.InterpolationMode = InterpolationMode.HighQualityBicubic;
        canvasG.PixelOffsetMode = PixelOffsetMode.HighQuality;
        canvasW = w; canvasH = h;
    }

    void DrawBubble(Graphics g, string text, int w)
    {
        Font f = bubbleFont;
        if (f == null) return;
        SizeF ts = g.MeasureString(text, f);
        float padX = 14, padY = 9;
        float bw = ts.Width + padX * 2;
        float bh = ts.Height + padY * 2;
        float bx = (w - bw) / 2f;
        float by = 8f;

        using (GraphicsPath path = Rounded(new RectangleF(bx, by, bw, bh), 14))
        {
            using (SolidBrush b = new SolidBrush(Color.FromArgb(232, 250, 254, 255))) g.FillPath(b, path);
            using (Pen p = new Pen(Color.FromArgb(180, 143, 227, 216), 1.2f)) g.DrawPath(p, path);
        }
        using (SolidBrush tb = new SolidBrush(Color.FromArgb(255, 24, 58, 74)))
            g.DrawString(text, f, tb, bx + padX, by + padY);

        // 小尖角
        using (SolidBrush b2 = new SolidBrush(Color.FromArgb(232, 250, 254, 255)))
        {
            PointF[] tri = {
                new PointF(w/2f - 6, by + bh - 1),
                new PointF(w/2f + 6, by + bh - 1),
                new PointF(w/2f, by + bh + 9)
            };
            g.FillPolygon(b2, tri);
        }
    }   // 字体是复用的，这里不再 Dispose

    GraphicsPath Rounded(RectangleF r, float rad)
    {
        GraphicsPath p = new GraphicsPath();
        p.AddArc(r.X, r.Y, rad * 2, rad * 2, 180, 90);
        p.AddArc(r.Right - rad * 2, r.Y, rad * 2, rad * 2, 270, 90);
        p.AddArc(r.Right - rad * 2, r.Bottom - rad * 2, rad * 2, rad * 2, 0, 90);
        p.AddArc(r.X, r.Bottom - rad * 2, rad * 2, rad * 2, 90, 90);
        p.CloseFigure();
        return p;
    }

    void PushLayer(Bitmap bmp)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = SelectObject(memDc, hBitmap);
        try
        {
            POINT dst = new POINT(Left, Top);
            SIZE size = new SIZE(bmp.Width, bmp.Height);
            POINT src = new POINT(0, 0);
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = AC_SRC_ALPHA;
            UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref bf, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    [STAThread]
    static void Main()
    {
        string dir = AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        try { SetProcessDPIAware(); } catch { }
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        try { Application.Run(new PetForm(dir)); }
        catch (Exception ex) { try { File.AppendAllText(Path.Combine(dir, "debug.log"), "fatal: " + ex + Environment.NewLine); } catch { } }
    }
}
