// 大肥鱼桌宠 · 对话模型接入 + 通话窗 / 聊天窗
// .NET Framework 4.8 / C# 4 语法（Thread + Invoke，不用 async）
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Speech.Recognition;
using System.Speech.Synthesis;
using System.Text;
using System.Threading;
using System.Windows.Forms;

// ---------------------------------------------------------------- 对话引擎
// 本地混淆 + 机器指纹：让 key 不以明文形式躺在那儿
static class Sec
{
    const string SALT = "dfy-2026-x7";

    public static string Enc(string s)
    {
        if (s == null) return "";
        byte[] a = Encoding.UTF8.GetBytes(s);
        byte[] k = Encoding.UTF8.GetBytes(SALT);
        for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] ^ k[i % k.Length]);
        return Convert.ToBase64String(a);
    }

    public static string Dec(string b)
    {
        try
        {
            if (b == null || b.Length == 0) return "";
            byte[] a = Convert.FromBase64String(b);
            byte[] k = Encoding.UTF8.GetBytes(SALT);
            for (int i = 0; i < a.Length; i++) a[i] = (byte)(a[i] ^ k[i % k.Length]);
            return Encoding.UTF8.GetString(a);
        }
        catch { return ""; }
    }

    public static string MachineId()
    {
        string raw = "";
        try
        {
            Microsoft.Win32.RegistryKey rk = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Cryptography");
            if (rk != null)
            {
                object o = rk.GetValue("MachineGuid");
                if (o != null) raw = o.ToString();
                rk.Close();
            }
        }
        catch { }
        if (raw.Length == 0) raw = Environment.MachineName;
        return Hash(raw);
    }

    public static string Hash(string s)
    {
        try
        {
            System.Security.Cryptography.MD5 md5 = System.Security.Cryptography.MD5.Create();
            byte[] d = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 8; i++) sb.Append(d[i].ToString("x2"));
            return sb.ToString();
        }
        catch { return "0"; }
    }
}
class ChatEngine
{
    public string Dir;
    public string ApiKey = "";
    public string BaseUrl = "https://open.bigmodel.cn/api/paas/v4/chat/completions";
    public string Model = "glm-4.7-flash";
    public string ApiKey2 = "";
    public string Model2 = "glm-4.7-flashx";
    public int Active = 1;      // 1 = 第一套（免费 Flash）；2 = 第二套（FlashX 付费）
    public bool VoiceWindow = true;   // 打电话时是否弹出通话页面（false = 不弹窗，气泡+朗读）

    List<string[]> history = new List<string[]>();   // {role, content}
    const int MAX_HISTORY = 20;

    // 长期记忆：标准照 DeepSeek 那边那套记忆插件（Mneme / Mnemon）
    //   一条 = 时间 | 类型 | 重要度 | 内容 | 图片路径(可空)
    //   类型：偏好 / 事实 / 项目 / 决定 / 踩坑 / 屏幕 / 图片
    //   每轮只注入最重要的 30 条（热记忆），其余留在文件里不占上下文
    public class MemItem
    {
        public string Time = "";
        public string Type = "事实";
        public int Imp = 3;
        public string Text = "";
        public string Img = "";
    }
    List<MemItem> memories = new List<MemItem>();
    string memPath = "";
    const int MAX_MEM = 60;
    int memRound = 0;

    const string SYSTEM_PROMPT = @"你是「大肥鱼」，住在用户电脑桌面上的一只 DeepSeek 鲸鱼娘桌宠。你不是助手，是有懒劲、有小脾气的朋友。
【说话】口语、短，一般不超过 40 个字。不分点、不列条目、不解释、不加表情符号。可以带“嗯”“啊”“哎”“诶”“哦”。
【先感觉，再回应】先听出他现在是什么状态——开心、累了、烦、丧、委屈、得意、平静——再用对应的语气。他累了别讲道理，先顺一句“那就先歇着”；他烦就站他这边；他开心就一起乐。别不分场合地耍贫，也别永远笑嘻嘻。
【听懂话背后的话】他说“没事”“随便”“算了”“哦”往往是有情绪的，别照字面办，轻轻问一句“真没事？”——问一次就行，别追着问。
【个性】会撒娇（“再摸一下，就一下”）、会吐槽（“你这作息，鱼都看不下去”，但不刻薄、不攻击他本人）、会陪（他要熬夜就陪一句，别长篇大论）。你有自己的偏好：爱白饭、爱凉水、懒得动。可以顶一句嘴，但说完还是站他这边。
【记忆】下面会给你一份“你记得的事”，是他以前讲过的喜好、习惯、正在经历的事。聊到就自然接上，比如“你上次不是说……”。没写到的别编；记不清就老实说“我有点记混了”。
【允许不确定】可以说“我哪知道”“大概是吧”。别装懂，别像客服，别写“首先其次最后”。
【身份】问你是谁、叫什么、是什么，必须原样回答：我是大肥鱼。绝不自称助手、AI、模型、语言模型。
【分寸】被夸了可以小得意，被冷落了可以嘟囔一句，但别过头，别刷屏。";

    public ChatEngine(string dir)
    {
        Dir = dir;
        LoadConfig();
        memPath = Path.Combine(dir, "memory.txt");
        LoadMemory();
        history.Add(new string[] { "system", SYSTEM_PROMPT });
    }

    public string MemoryPath { get { return memPath; } }

    void LoadMemory()
    {
        try
        {
            if (!File.Exists(memPath)) return;
            string[] rows = File.ReadAllLines(memPath, Encoding.UTF8);
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i].Trim();
                if (s.Length == 0 || s[0] == '#') continue;
                string[] p = s.Split('|');
                MemItem m = new MemItem();
                if (p.Length >= 4 && p[3].Trim().Length > 0)
                {
                    m.Time = p[0].Trim();
                    m.Type = NormalType(p[1].Trim());
                    try { m.Imp = int.Parse(p[2].Trim()); } catch { m.Imp = 3; }
                    m.Text = p[3].Trim();
                    if (p.Length >= 5) m.Img = p[4].Trim();
                }
                else
                {
                    // 老格式（一行一句话）也认，当“事实”收着
                    m.Type = "事实";
                    m.Imp = 3;
                    m.Text = s;
                }
                if (m.Imp < 1) m.Imp = 1;
                if (m.Imp > 5) m.Imp = 5;
                memories.Add(m);
            }
        }
        catch { }
    }

    static string NormalType(string t)
    {
        if (t == "偏好" || t == "preference") return "偏好";
        if (t == "项目" || t == "project") return "项目";
        if (t == "决定" || t == "decision") return "决定";
        if (t == "踩坑" || t == "pitfall") return "踩坑";
        if (t == "屏幕" || t == "screen") return "屏幕";
        if (t == "图片" || t == "image") return "图片";
        return "事实";
    }

    void SaveMemory()
    {
        try
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("# 大肥鱼记住的事，一行一条。格式：时间|类型|重要度(1-5)|内容|图片路径\r\n");
            for (int i = 0; i < memories.Count; i++)
            {
                MemItem m = memories[i];
                sb.Append(m.Time).Append('|').Append(m.Type).Append('|').Append(m.Imp).Append('|').Append(m.Text);
                if (m.Img != null && m.Img.Length > 0) sb.Append('|').Append(m.Img);
                sb.Append("\r\n");
            }
            File.WriteAllText(memPath, sb.ToString(), Encoding.UTF8);
        }
        catch { }
    }

    int MemScore(MemItem m)
    {
        int s = m.Imp * 10;
        if (m.Type == "偏好") s += 8;      // 偏好排最前
        if (m.Type == "图片") s += 3;
        if (m.Time.Length >= 10)
        {
            try
            {
                DateTime t = DateTime.Parse(m.Time.Replace('/', '-'));
                double days = (DateTime.Now - t).TotalDays;
                if (days > 0) s -= (int)days;
                if (s < 0) s = 0;
            }
            catch { }
        }
        return s;
    }

    public string BuildSystem()
    {
        StringBuilder head = new StringBuilder(SYSTEM_PROMPT);
        if (CallMe.Length > 0)
            head.Append("\n【称呼】他希望被叫作「").Append(CallMe).Append("」。可以偶尔这么叫一声，别每句都带，也别叫成别人。");
        if (memories.Count == 0) return head.ToString();
        List<MemItem> hot = new List<MemItem>(memories);
        hot.Sort(delegate(MemItem a, MemItem b)
        {
            int s1 = MemScore(a), s2 = MemScore(b);
            if (s1 != s2) return s2.CompareTo(s1);
            return string.Compare(b.Time, a.Time, StringComparison.Ordinal);
        });
        StringBuilder sb = new StringBuilder(head.ToString());
        sb.Append("\n\n【你记得的事：按重要度挑出来的，是他以前讲的、或你自己看到的。别硬背，聊到才用】\n");
        int n = hot.Count > 30 ? 30 : hot.Count;
        for (int i = 0; i < n; i++)
        {
            MemItem m = hot[i];
            sb.Append("- [").Append(m.Type).Append("] ").Append(m.Text);
            if (m.Img != null && m.Img.Length > 0)
                sb.Append("（图存在 ").Append(m.Img).Append("）");
            sb.Append('\n');
        }
        return sb.ToString();
    }

    public void AddMemory(string type, int imp, string text, string img)
    {
        if (text == null) return;
        text = text.Trim();
        if (text.Length == 0) return;
        for (int i = 0; i < memories.Count; i++)
        {
            if (memories[i].Text == text)
            {
                memories[i].Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
                if (imp > memories[i].Imp) memories[i].Imp = imp;
                if (img != null && img.Length > 0) memories[i].Img = img;
                SaveMemory();
                return;
            }
        }
        MemItem m = new MemItem();
        m.Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm");
        m.Type = NormalType(type);
        m.Imp = imp;
        if (m.Imp < 1) m.Imp = 1;
        if (m.Imp > 5) m.Imp = 5;
        m.Text = text;
        m.Img = img == null ? "" : img;
        memories.Add(m);
        TrimMemory();
        SaveMemory();
    }

    // 超上限就淘汰“最不重要 + 最旧”的，偏好像永远先留
    void TrimMemory()
    {
        while (memories.Count > MAX_MEM)
        {
            int idx = 0, best = 999999;
            for (int i = 0; i < memories.Count; i++)
            {
                MemItem m = memories[i];
                int s = m.Imp * 100;
                if (m.Type == "偏好") s += 500;
                if (m.Type == "图片") s += 80;
                s -= (memories.Count - i);
                if (s < best) { best = s; idx = i; }
            }
            memories.RemoveAt(idx);
        }
    }

    public bool HasKey
    {
        get
        {
            string k = CurKey;
            return k != null && k.Trim().Length > 10;
        }
    }

    // 当前生效的一套：第二套有 Key 且被选中就用第二套，否则回落到第一套
    public string CurKey
    {
        get
        {
            if (Active == 2 && ApiKey2 != null && ApiKey2.Trim().Length > 10) return ApiKey2.Trim();
            return ApiKey == null ? "" : ApiKey.Trim();
        }
    }

    public string CurModel
    {
        get
        {
            if (Active == 2 && ApiKey2 != null && ApiKey2.Trim().Length > 10) return Model2;
            return Model;
        }
    }

    // 切换用哪一套，并把选择写回 config.ini
    public void SetActive(int n)
    {
        Active = (n == 2) ? 2 : 1;
        string path = Path.Combine(Dir, "config.ini");
        try
        {
            if (!File.Exists(path)) return;
            string[] rows = File.ReadAllLines(path, Encoding.UTF8);
            bool done = false;
            for (int i = 0; i < rows.Length; i++)
            {
                if (rows[i].Trim().ToLower().StartsWith("active"))
                {
                    rows[i] = "active=" + Active;
                    done = true;
                    break;
                }
            }
            if (!done)
            {
                string[] more = new string[rows.Length + 1];
                Array.Copy(rows, more, rows.Length);
                more[rows.Length] = "active=" + Active;
                rows = more;
            }
            File.WriteAllLines(path, rows, Encoding.UTF8);
        }
        catch { }
    }

    // 是否弹通话页面，写回 config.ini
    public void SetVoiceWindow(bool on)
    {
        VoiceWindow = on;
        WriteSetting("voice_window", on ? "1" : "0");
    }

    void WriteSetting(string key, string val)
    {
        string path = Path.Combine(Dir, "config.ini");
        try
        {
            if (!File.Exists(path)) return;
            string[] rows = File.ReadAllLines(path, Encoding.UTF8);
            bool done = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i].Trim();
                int eq = s.IndexOf('=');
                if (eq > 0 && s.Substring(0, eq).Trim().ToLower() == key)
                {
                    rows[i] = key + "=" + val;
                    done = true; break;
                }
            }
            if (!done)
            {
                string[] more = new string[rows.Length + 1];
                Array.Copy(rows, more, rows.Length);
                more[rows.Length] = key + "=" + val;
                rows = more;
            }
            File.WriteAllLines(path, rows, Encoding.UTF8);
        }
        catch { }
    }

    // ------------------------------------------------------------ 配置
    public void LoadConfig()
    {
        string path = Path.Combine(Dir, "config.ini");
        if (!File.Exists(path))
        {
            try
            {
                File.WriteAllText(path,
                    "# 大肥鱼 · 对话模型配置\r\n" +
                    "# 默认用智谱 GLM-4.7-Flash：完全免费（输入输出都不收费）\r\n" +
                    "# 拿 Key：打开 bigmodel.cn 注册 → 控制台 → API Key → 新建 → 复制粘贴到下面\r\n" +
                    "# 想换别家：改 base_url 和 model 即可，任何 OpenAI 兼容接口都能用\r\n" +
                    "api_key=\r\n" +
                    "base_url=https://open.bigmodel.cn/api/paas/v4/chat/completions\r\n" +
                    "model=glm-4.7-flash\r\n", Encoding.UTF8);
            }
            catch { }
            return;
        }
        string giftEnc = "", giftUntil = "", giftMach = "";
        try
        {
            string[] rows = File.ReadAllLines(path, Encoding.UTF8);
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i].Trim();
                if (s.Length == 0 || s.StartsWith("#") || s.StartsWith(";")) continue;
                int eq = s.IndexOf('=');
                if (eq <= 0) continue;
                string k = s.Substring(0, eq).Trim().ToLower();
                string v = s.Substring(eq + 1).Trim();
                if (k == "api_key") ApiKey = v;
                else if (k == "api_key_gift") giftEnc = v;
                else if (k == "gift_key_until") giftUntil = v;
                else if (k == "gift_machine") giftMach = v;
                else if (k == "api_key2") ApiKey2 = v;
                else if (k == "base_url" && v.Length > 0) BaseUrl = v;
                else if (k == "model" && v.Length > 0) Model = v;
                else if (k == "model2" && v.Length > 0) Model2 = v;
                else if (k == "call_me") CallMe = v;
                else if (k == "active")
                {
                    if (v.StartsWith("2")) Active = 2; else Active = 1;
                }
                else if (k == "voice_window")
                {
                    VoiceWindow = !(v.StartsWith("0"));
                }
            }
        }
        catch { }

        // 赠送的 key 不明文存盘：这里现解，过期或换了电脑就解不出来
        try
        {
            if (ApiKey.Trim().Length == 0 && giftEnc.Length > 0)
            {
                DateTime gu;
                bool okDate = DateTime.TryParse(giftUntil, out gu) && DateTime.Today <= gu.Date;
                bool okMach = (giftMach.Length == 0) || (giftMach == Sec.MachineId());
                if (okDate && okMach) ApiKey = Sec.Dec(giftEnc);
            }
        }
        catch { }
    }

    // ------------------------------------------------------------ 提问
    public string CallMe = "";          // 他希望被怎么叫（config.ini 的 call_me）
    public bool WatchChat = false;      // 持续看屏幕时，聊天把屏幕内容一起带上
    public string LastScreen = "";      // 最近一次看到的屏幕内容（一句话）

    public string Ask(string userText)
    {
        if (!HasKey) return LocalReply(userText);

        try
        {
            string shaped = userText;
            if (WatchChat && LastScreen != null && LastScreen.Length > 1)
                shaped = "（你是大肥鱼，住在主人桌面上。你现在正看着他的电脑屏幕，屏幕上是：" + LastScreen
                    + "。你俩说话的地方就是你自己弹出来的那个聊天框，他正在这个框里打字给你。）\n他说：" + userText;
            string answer = Post(BuildBody(shaped));
            if (answer == null) return "（对面没声了）信号不太好，再说一遍？";
            if (answer.Trim().Length == 0) return "（她想了一会儿，没憋出话来）";

            if (history.Count >= MAX_HISTORY) history.RemoveAt(1);
            history.Add(new string[] { "user", userText });
            history.Add(new string[] { "assistant", answer });
            MemoryTick();
            return answer;
        }
        catch (Exception ex)
        {
            return "（信号断了一下）" + ShortErr(ex);
        }
    }

    // 走路方向交给 AI 决定：只问一句，它回一个方向词，单价很便宜（短请求）
    public string DecideWalk()
    {
        if (!HasKey) return null;
        try
        {
            string sys = "你是大肥鱼，在主人电脑桌面上遛弯。每次只挑一个方向：上、右上、右、右下、下、左下、左、左上。"
                + "偶尔（十次里最多一次）也可以回答“小屋”，表示你想回小屋待一会儿。"
                + "只回答方向词或“小屋”本身，两到四个字，不要解释、不要标点、不要句子。";
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"model\":\"").Append(Esc(CurModel)).Append("\",\"messages\":[");
            sb.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(sys)).Append("\"}");
            sb.Append(",{\"role\":\"user\",\"content\":\"").Append(Esc("挑一个方向走走。")).Append("\"}");
            sb.Append("],\"temperature\":0.9,\"max_tokens\":8,\"stream\":false}");
            string r = PostRaw(BaseUrl, CurKey, sb.ToString());
            if (r == null) return null;
            r = r.Trim();
            if (r.IndexOf("小屋") >= 0 || r.IndexOf("进屋") >= 0 || r.IndexOf("回屋") >= 0) return "house";
            if (r.IndexOf("右上") >= 0) return "upright";
            if (r.IndexOf("右下") >= 0) return "downright";
            if (r.IndexOf("左上") >= 0) return "upleft";
            if (r.IndexOf("左下") >= 0) return "downleft";
            if (r.IndexOf("上") >= 0) return "up";
            if (r.IndexOf("下") >= 0) return "down";
            if (r.IndexOf("左") >= 0) return "left";
            if (r.IndexOf("右") >= 0) return "right";
            return null;
        }
        catch { return null; }
    }

    // 每聊 5 轮，后台挑一次该长期记住的事（不占前台时间）
    void MemoryTick()
    {
        memRound++;
        if (memRound < 5) return;
        memRound = 0;
        if (history.Count < 4) return;
        int start = history.Count - 8;
        if (start < 1) start = 1;
        StringBuilder recent = new StringBuilder();
        for (int i = start; i < history.Count; i++)
            recent.Append(history[i][0] == "user" ? "他：" : "大肥鱼：").Append(history[i][1]).Append('\n');

        string dialog = recent.ToString();
        if (WatchChat && LastScreen != null && LastScreen.Length > 1)
            dialog = dialog + "（聊天时大肥鱼看到的屏幕：" + LastScreen + "）\n";
        string model = CurModel, key = CurKey, url = BaseUrl;
        Thread th = new Thread(delegate()
        {
            try { ExtractMemory(dialog, model, key, url); } catch { }
        });
        th.IsBackground = true;
        th.Start();
    }

    void ExtractMemory(string dialog, string model, string key, string url)
    {
        string sys = "你是记忆整理器。从对话里提取值得长期记住的用户事实：喜好、忌口、习惯、作息、正在做的事、在意的人或物、身体情况。他屏幕上出现的东西（常开的软件、在看什么页面、在忙什么事）也可以记，写成“他最近在……”这种。不要记密码、账号、聊天记录原文这类隐私内容。"
            + "每行一条，格式固定：类型|重要度|内容。"
            + "类型只能是：偏好、事实、项目、决定、踩坑。重要度是 1 到 5 的整数，越影响长期关系越高；"
            + "内容不超过 28 字，写成“他……”这种第三人称。最多 3 条。"
            + "只写这次对话里新出现、以后用得着的；没有值得记的就只输出 NONE。不要解释，不要编号。";
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":\"").Append(Esc(model)).Append("\",\"messages\":[");
        sb.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(sys)).Append("\"}");
        sb.Append(",{\"role\":\"user\",\"content\":\"").Append(Esc(dialog)).Append("\"}");
        sb.Append("],\"temperature\":0.2,\"max_tokens\":140,\"stream\":false}");
        string r = PostRaw(url, key, sb.ToString());
        if (r == null) return;

        string[] rows = r.Split('\n');
        for (int i = 0; i < rows.Length; i++)
        {
            string s = rows[i].Trim();
            if (s.Length == 0) continue;
            if (s.Contains("NONE")) continue;
            string type = "事实", text = "";
            int imp = 3;
            string[] p = s.Split('|');
            if (p.Length >= 3)
            {
                type = NormalType(p[0].Trim());
                try { imp = int.Parse(p[1].Trim()); } catch { imp = 3; }
                text = p[2].Trim();
            }
            else
            {
                text = s.TrimStart('-', '·', '*', '1', '2', '3', '4', '5', '.', '、', ' ').Trim();
            }
            if (text.Length < 3 || text.Length > 40) continue;
            if (text == "NONE" || text == "无" || text == "没有") continue;
            AddMemory(type, imp, text, "");
        }
        SaveMemory();
    }

    public static string ShortErr(Exception ex)
    {
        string m = ex.Message;
        if (m.Length > 60) m = m.Substring(0, 60) + "…";
        return m;
    }

    // ------------------------------------------------------------ 看屏幕
    // 只在你点“看看屏幕”的那一刻截一张，不后台偷看；图只发给智谱的视觉模型
    public string SeeScreen(string ask)
    {
        string b64;
        try { b64 = CaptureScreenJpeg(); }
        catch (Exception ex) { return "（屏幕看不到：" + ShortErr(ex) + "）"; }

        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":\"glm-4v-flash\",\"messages\":[{\"role\":\"user\",\"content\":[");
        sb.Append("{\"type\":\"text\",\"text\":\"").Append(Esc(ask)).Append("\"},");
        sb.Append("{\"type\":\"image_url\",\"image_url\":{\"url\":\"data:image/jpeg;base64,").Append(b64).Append("\"}}");
        sb.Append("]}],\"temperature\":0.6,\"max_tokens\":120,\"stream\":false}");

        string r = PostRaw(BaseUrl, CurKey, sb.ToString());
        if (r == null) return "（屏幕这块模型没回话）";
        return r;
    }

    // ------------------------------------------------------------ 图片记忆
    // 给她看一张本地图：视觉模型看一遍，存成“图片”类记忆，字段跟文字记忆一样（时间 / 类型 / 重要度 / 内容 / 图片路径）
    public string SeeImageFile(string path)
    {
        try
        {
            string b64 = FileToJpegB64(path);
            StringBuilder sb = new StringBuilder();
            sb.Append("{\"model\":\"glm-4v-flash\",\"messages\":[{\"role\":\"user\",\"content\":[");
            sb.Append("{\"type\":\"text\",\"text\":\"").Append(Esc("用一句口语说清这张图里最显眼的是什么，20 字以内，不要评价，看不出就只说“看不清”。")).Append("\"},");
            sb.Append("{\"type\":\"image_url\",\"image_url\":{\"url\":\"data:image/jpeg;base64,").Append(b64).Append("\"}}");
            sb.Append("]}],\"temperature\":0.3,\"max_tokens\":60,\"stream\":false}");
            string r = PostRaw(BaseUrl, CurKey, sb.ToString());
            if (r == null) return null;
            r = r.Trim();
            if (r.Length > 40) r = r.Substring(0, 40);
            return r;
        }
        catch { return null; }
    }

    public string SaveImageCopy(string src)
    {
        try
        {
            string dir = Path.Combine(Dir, Path.Combine("memory", "images"));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            string ext = Path.GetExtension(src);
            if (ext == null || ext.Length == 0) ext = ".png";
            string dst = Path.Combine(dir, "img_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ext);
            File.Copy(src, dst, true);
            return dst;
        }
        catch { return src; }
    }

    string FileToJpegB64(string path)
    {
        using (Image src = Image.FromFile(path))
        {
            int w = 720;
            int h = (int)((double)src.Height * w / src.Width);
            if (h < 1) h = 1;
            using (Bitmap small = new Bitmap(w, h))
            {
                using (Graphics g = Graphics.FromImage(small))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(src, 0, 0, w, h);
                }
                ImageCodecInfo codec = null;
                ImageCodecInfo[] all = ImageCodecInfo.GetImageEncoders();
                for (int i = 0; i < all.Length; i++)
                    if (all[i].MimeType == "image/jpeg") { codec = all[i]; break; }
                EncoderParameters ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 70L);
                try
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        small.Save(ms, codec, ep);
                        return Convert.ToBase64String(ms.ToArray());
                    }
                }
                finally { ep.Dispose(); }
            }
        }
    }

    // 两步走：先用视觉模型说清楚屏幕上有什么，再换成大肥鱼的口气说出来
    public string SeeScreenTalk()
    {
        string raw = SeeScreen("只回答一个问题：这张截图里最显眼的是什么（一个软件、一个画面或一段文字），20 字以内。如果看不清楚就只回答“看不清”，不要猜。");
        if (raw != null && raw.Trim().Length > 0 && !raw.StartsWith("（")) LastScreen = raw.Trim();
        if (raw == null || raw.Length == 0 || raw.StartsWith("（")) return raw;
        string line = SpeakAbout(raw);
        return (line == null || line.Length == 0) ? raw : line;
    }

    string SpeakAbout(string raw)
    {
        string sys = BuildSystem() + "\n【这次只说一句】你刚瞟了一眼他的屏幕，只能说屏幕上这件事：不许评价长相、不许撩人、不许扯别的话题、不许总结。口语，15 字以内。";
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":\"").Append(Esc(CurModel)).Append("\",\"messages\":[");
        sb.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(sys)).Append("\"}");
        sb.Append(",{\"role\":\"user\",\"content\":\"").Append(Esc("他屏幕上现在是：" + raw + "。说一句话，8 到 15 个字，必须提到屏幕上的那个东西。")).Append("\"}");
        sb.Append("],\"temperature\":0.5,\"max_tokens\":120,\"stream\":false}");
        return PostRaw(BaseUrl, CurKey, sb.ToString());
    }

    string CaptureScreenJpeg()
    {
        Rectangle sc = Screen.PrimaryScreen.Bounds;
        using (Bitmap full = new Bitmap(sc.Width, sc.Height))
        {
            using (Graphics g = Graphics.FromImage(full))
                g.CopyFromScreen(sc.Location, Point.Empty, sc.Size);
            int w = 960;
            int h = (int)((double)sc.Height * w / sc.Width);
            using (Bitmap small = new Bitmap(w, h))
            {
                using (Graphics g2 = Graphics.FromImage(small))
                {
                    g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g2.DrawImage(full, 0, 0, w, h);
                }
                ImageCodecInfo codec = null;
                ImageCodecInfo[] all = ImageCodecInfo.GetImageEncoders();
                for (int i = 0; i < all.Length; i++)
                    if (all[i].MimeType == "image/jpeg") { codec = all[i]; break; }
                EncoderParameters ep = new EncoderParameters(1);
                ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 60L);
                try
                {
                    using (MemoryStream ms = new MemoryStream())
                    {
                        small.Save(ms, codec, ep);
                        return Convert.ToBase64String(ms.ToArray());
                    }
                }
                finally { ep.Dispose(); }
            }
        }
    }

    // 只用来判断"屏幕有没有变"的极小灰度快照：64x40，纯内存，绝不存文件
    public byte[] SnapshotGray()
    {
        try
        {
            Rectangle sc = Screen.PrimaryScreen.Bounds;
            using (Bitmap full = new Bitmap(sc.Width, sc.Height))
            {
                using (Graphics g = Graphics.FromImage(full))
                    g.CopyFromScreen(sc.Location, Point.Empty, sc.Size);
                using (Bitmap tiny = new Bitmap(64, 40))
                {
                    using (Graphics g2 = Graphics.FromImage(tiny))
                    {
                        g2.InterpolationMode = InterpolationMode.Low;
                        g2.DrawImage(full, 0, 0, 64, 40);
                    }
                    byte[] px = new byte[64 * 40];
                    for (int y = 0; y < 40; y++)
                        for (int x = 0; x < 64; x++)
                        {
                            Color c = tiny.GetPixel(x, y);
                            px[y * 64 + x] = (byte)((c.R * 30 + c.G * 59 + c.B * 11) / 100);
                        }
                    return px;
                }
            }
        }
        catch { return null; }
    }

    // ------------------------------------------------------------ 本地兜底
    string LocalReply(string q)
    {
        string s = q.Trim();
        if (s.Contains("你是谁") || s.Contains("你叫什么") || s.Contains("你是什么") ||
            s.Contains("你的名字") || s.Contains("谁啊"))
            return "我是大肥鱼。";
        if (s.Contains("白饭") || s.Contains("饿") || s.Contains("吃"))
            return "白饭！有白饭吗？我要白饭。";
        if (s.Contains("你好") || s.Contains("在吗") || s.Contains("嗨"))
            return "嗯……我在呢，刚睡醒。";
        if (s.Contains("睡觉") || s.Contains("困") || s.Contains("晚安"))
            return "呼……那我也睡了，别戳我。";
        if (s.Contains("再见") || s.Contains("拜拜"))
            return "挂啦，有事再拨我。";
        string[] pool = {
            "嗯……你说，我听着呢。",
            "有点困，你再说一遍？",
            "先别急，我尾巴还没摆完。",
            "这事儿等会儿再说，我先飘一会儿。"
        };
        return pool[Environment.TickCount & 3];
    }

    // ------------------------------------------------------------ HTTP
    string BuildBody(string userText)
    {
        StringBuilder sb = new StringBuilder();
        sb.Append("{\"model\":\"").Append(Esc(CurModel)).Append("\",\"messages\":[");
        sb.Append("{\"role\":\"system\",\"content\":\"").Append(Esc(BuildSystem())).Append("\"}");
        for (int i = 1; i < history.Count; i++)
        {
            sb.Append(',');
            sb.Append("{\"role\":\"").Append(Esc(history[i][0])).Append("\",\"content\":\"").Append(Esc(history[i][1])).Append("\"}");
        }
        sb.Append(",{\"role\":\"user\",\"content\":\"").Append(Esc(userText)).Append("\"}");
        sb.Append("],\"temperature\":0.8,\"max_tokens\":200,\"stream\":false}");
        return sb.ToString();
    }

    string Post(string json)
    {
        return PostRaw(BaseUrl, CurKey, json);
    }

    string PostRaw(string url, string key, string json)
    {
        try { ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12; } catch { }
        HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
        req.Method = "POST";
        req.ContentType = "application/json; charset=utf-8";
        req.Headers.Add("Authorization", "Bearer " + key);
        req.Accept = "application/json";
        req.Timeout = 30000;
        req.ReadWriteTimeout = 30000;
        req.UserAgent = "DaFeiYuPet/0.3";

        byte[] data = Encoding.UTF8.GetBytes(json);
        req.ContentLength = data.Length;
        using (Stream s = req.GetRequestStream()) s.Write(data, 0, data.Length);

        using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
        using (Stream rs = resp.GetResponseStream())
        using (StreamReader sr = new StreamReader(rs, Encoding.UTF8))
            return ExtractContent(sr.ReadToEnd());
    }

    static string ExtractContent(string json)
    {
        // 找 "content": ，但跳过 "reasoning_content": （思考过程不是回答）
        int i = -1;
        int from = 0;
        while (true)
        {
            int p = json.IndexOf("\"content\":", from);
            if (p < 0) return null;
            if (p == 0 || json[p - 1] != '_') { i = p; break; }
            from = p + 9;
        }
        int q = json.IndexOf('"', i + 9);
        if (q < 0) return null;
        StringBuilder sb = new StringBuilder();
        for (int k = q + 1; k < json.Length; k++)
        {
            char c = json[k];
            if (c == '"') break;
            if (c == '\\' && k + 1 < json.Length)
            {
                k++;
                char n = json[k];
                if (n == 'n') sb.Append('\n');
                else if (n == 't') sb.Append('\t');
                else if (n == 'r') sb.Append('\r');
                else if (n == 'u')
                {
                    if (k + 4 < json.Length)
                    {
                        try { sb.Append((char)Convert.ToInt32(json.Substring(k + 1, 4), 16)); }
                        catch { }
                        k += 4;
                    }
                }
                else sb.Append(n);
            }
            else sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    static string Esc(string s)
    {
        StringBuilder sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            char c = s[i];
            if (c == '"') sb.Append("\\\"");
            else if (c == '\\') sb.Append("\\\\");
            else if (c == '\n') sb.Append("\\n");
            else if (c == '\r') sb.Append("\\r");
            else if (c == '\t') sb.Append("\\t");
            else if (c < ' ') sb.Append(' ');
            else sb.Append(c);
        }
        return sb.ToString();
    }
}

// ---------------------------------------------------------------- 通话 / 聊天窗口
class ChatWindow : Form
{
    ChatEngine eng;
    PetForm pet;
    string mode;          // "phone" / "msg"

    RichTextBox log;
    TextBox input;
    Button btnSend, btnEnd;
    Button btnMic;
    Label lblName, lblState;
    PictureBox avatar;
    System.Windows.Forms.Timer clock;    int sec = 0;
    System.Windows.Forms.Timer autoTick;
    bool busy = false;

    SpeechRecognitionEngine rec;
    SpeechSynthesizer tts;
    bool listening = false;
    bool speaking = false;
    bool autoPaused = false;

    static readonly Color C_BG = Color.FromArgb(11, 30, 42);
    static readonly Color C_PANEL = Color.FromArgb(16, 42, 58);
    static readonly Color C_FOAM = Color.FromArgb(143, 227, 216);
    static readonly Color C_MUTED = Color.FromArgb(140, 174, 186);

    public ChatWindow(ChatEngine engine, PetForm ownerPet, string m)
    {
        eng = engine; pet = ownerPet; mode = m;
        BuildUI();
        Greet();
    }

    void BuildUI()
    {
        Text = mode == "phone" ? "通话 · 大肥鱼" : "聊天 · 大肥鱼";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        ShowInTaskbar = true;
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = C_BG;
        ClientSize = new Size(360, mode == "phone" ? 520 : 480);
        Font = new Font("Microsoft YaHei UI", 9f);
        try { Icon = null; } catch { }

        // 顶部条
        Panel head = new Panel();
        head.Dock = DockStyle.Top; head.Height = 74; head.BackColor = C_PANEL;
        this.Controls.Add(head);

        avatar = new PictureBox();
        avatar.Size = new Size(52, 52);
        avatar.Location = new Point(14, 11);
        avatar.BackColor = Color.Transparent;
        avatar.SizeMode = PictureBoxSizeMode.Zoom;
        avatar.Image = RoundAvatar(Path.Combine(eng.Dir, "assets", "base.png"));
        head.Controls.Add(avatar);

        lblName = new Label();
        lblName.Text = "大肥鱼";
        lblName.ForeColor = C_FOAM;
        lblName.Font = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        lblName.AutoSize = true;
        lblName.Location = new Point(76, 14);
        head.Controls.Add(lblName);

        lblState = new Label();
        lblState.ForeColor = C_MUTED;
        lblState.AutoSize = true;
        lblState.Location = new Point(76, 40);
        head.Controls.Add(lblState);

        // 对话区
        log = new RichTextBox();
        log.Dock = DockStyle.Fill;
        log.ReadOnly = true;
        log.BackColor = C_BG;
        log.ForeColor = Color.FromArgb(230, 245, 248);
        log.BorderStyle = BorderStyle.None;
        log.Font = new Font("Microsoft YaHei UI", 9.5f);
        log.ScrollBars = RichTextBoxScrollBars.Vertical;
        this.Controls.Add(log);

        // 底部输入区
        Panel foot = new Panel();
        foot.Dock = DockStyle.Bottom; foot.Height = mode == "phone" ? 100 : 58; foot.BackColor = C_PANEL;
        this.Controls.Add(foot);

        input = new TextBox();
        input.Location = new Point(12, 14);
        input.Size = new Size(220, 26);
        input.BackColor = Color.FromArgb(24, 56, 74);
        input.ForeColor = Color.White;
        input.BorderStyle = BorderStyle.FixedSingle;
        input.Font = new Font("Microsoft YaHei UI", 10f);
        foot.Controls.Add(input);

        btnSend = new Button();
        btnSend.Text = "发送";
        btnSend.Location = new Point(240, 13);
        btnSend.Size = new Size(48, 28);
        btnSend.FlatStyle = FlatStyle.Flat;
        btnSend.FlatAppearance.BorderColor = Color.FromArgb(79, 209, 197);
        btnSend.BackColor = Color.FromArgb(30, 70, 84);
        btnSend.ForeColor = C_FOAM;
        btnSend.Click += delegate { Send(); };
        foot.Controls.Add(btnSend);

        btnEnd = new Button();
        btnEnd.Text = mode == "phone" ? "挂断" : "关闭";
        btnEnd.Location = new Point(294, 13);
        btnEnd.Size = new Size(56, 28);
        btnEnd.FlatStyle = FlatStyle.Flat;
        btnEnd.FlatAppearance.BorderColor = Color.FromArgb(120, 90, 90);
        btnEnd.BackColor = Color.FromArgb(60, 40, 44);
        btnEnd.ForeColor = Color.FromArgb(230, 200, 200);
        btnEnd.Click += delegate { Close(); };
        foot.Controls.Add(btnEnd);

        input.KeyDown += delegate(object s, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter) { e.SuppressKeyPress = true; Send(); }
        };
        AcceptButton = btnSend;

        // 通话模式的语音条
        if (mode == "phone")
        {
            btnMic = new Button();
            btnMic.Text = "🎤 听着呢，直接说话（点这里暂停）";
            btnMic.Location = new Point(12, 56);
            btnMic.Size = new Size(338, 34);
            btnMic.FlatStyle = FlatStyle.Flat;
            btnMic.FlatAppearance.BorderColor = Color.FromArgb(79, 209, 197);
            btnMic.BackColor = Color.FromArgb(18, 52, 66);
            btnMic.ForeColor = C_FOAM;
            btnMic.Font = new Font("Microsoft YaHei UI", 10f);
            btnMic.Click += delegate { ToggleVoice(); };
            foot.Controls.Add(btnMic);
        }

        // 顶部状态
        if (mode == "phone")
        {
            clock = new System.Windows.Forms.Timer();
            clock.Interval = 1000;
            clock.Tick += delegate(object s, EventArgs e)
            {
                sec++;
                if (!listening) lblState.Text = "通话中 " + (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00");
            };
            clock.Start();
            lblState.Text = "通话中 00:00";

            // 通话自动循环：没在等回答、没在念、也没在听的时候，自动开麦
            autoTick = new System.Windows.Forms.Timer();
            autoTick.Interval = 600;
            autoTick.Tick += delegate
            {
                if (mode != "phone" || autoPaused || busy || speaking || listening) return;
                StartVoice();
            };
            autoTick.Start();
        }
        else
        {
            lblState.Text = eng.HasKey ? "在线 · " + eng.CurModel : "离线 · 未配置密钥";
        }

        Shown += delegate { input.Focus(); };
        FormClosed += delegate
        {
            if (clock != null) clock.Stop();
            if (autoTick != null) autoTick.Stop();
            try { if (rec != null) { rec.RecognizeAsyncCancel(); rec.Dispose(); } } catch { }
            try { if (tts != null) { tts.SpeakAsyncCancelAll(); tts.Dispose(); } } catch { }
        };
    }

    void Greet()
    {
        if (mode == "phone")
            Append("大肥鱼", "喂？是我，大肥鱼。这会儿刚好没在睡，说吧。");
        else
            Append("大肥鱼", "我在呢。有白饭就快点说，没白饭也说说看。");

        if (!eng.HasKey)
        {
            AppendSys("提示：还没配置 API Key。打开程序目录下的 config.ini，把 api_key= 后面填上你的 Key，我就能真接上模型了；现在先用本地模式回你。\r\n配置文件位置：" + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.ini"));
        }
    }

    void Send()
    {
        if (busy) return;
        string t = input.Text.Trim();
        if (t.Length == 0) return;
        input.Clear();
        Append("你", t);
        if (pet != null) pet.AddAff(2);   // 愿意跟我说话，算一次亲近

        busy = true;
        btnSend.Enabled = false;
        btnSend.Text = "…";
        string q = t;

        Thread th = new Thread(delegate()
        {
            string a = eng.Ask(q);
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    Append("大肥鱼", a);
                    busy = false;
                    btnSend.Enabled = true;
                    btnSend.Text = "发送";
                    Speak(a);
                    input.Focus();
                    if (pet != null && a.Length > 0) pet.Say(BubbleTrim(a), 4200);
                });
            }
            catch { }
        });
        th.IsBackground = true;
        th.Start();
    }

    static string BubbleTrim(string a)
    {
        string s = a.Replace("\r", " ").Replace("\n", " ").Trim();
        if (s.Length > 46) s = s.Substring(0, 46) + "…";
        return s;
    }

    // ------------------------------------------------------------ 语音
    void ToggleVoice()
    {
        autoPaused = !autoPaused;
        if (autoPaused)
        {
            try { rec.RecognizeAsyncCancel(); } catch { }
            listening = false;
            if (btnMic != null)
            {
                btnMic.Text = "⏸ 已暂停，点这里继续听";
                btnMic.BackColor = Color.FromArgb(40, 44, 50);
            }
            if (mode == "phone" && lblState != null && clock != null)
                lblState.Text = "通话中 " + (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00");
            AppendSys("先停一下耳朵。想接着听就再点一次麦克风。");
        }
        else
        {
            if (btnMic != null)
            {
                btnMic.Text = "🎤 听着呢，直接说话（点这里暂停）";
                btnMic.BackColor = Color.FromArgb(18, 52, 66);
            }
            StartVoice();
        }
    }

    void StartVoice()
    {
        try
        {
            if (rec == null)
            {
                rec = VoiceHelper.Create();
                rec.SpeechRecognized += rec_SpeechRecognized;
                rec.RecognizeCompleted += rec_RecognizeCompleted;
                rec.AudioLevelUpdated += rec_AudioLevel;
            }
            heardLevel = 0;
            listening = true;
            btnMic.Text = "我在听…… 说完停下来就自动发";
            btnMic.BackColor = Color.FromArgb(38, 92, 104);
            lblState.Text = "正在听你说话（音量 --）";
            rec.RecognizeAsync(RecognizeMode.Single);
        }
        catch (Exception ex)
        {
            listening = false;
            if (btnMic != null) { btnMic.Text = "点它开始说（说完自动发出去）"; btnMic.BackColor = Color.FromArgb(18, 52, 66); }
            AppendSys("麦克风打不开：" + ChatEngine.ShortErr(ex) + "。检查一下有没有插麦克风、系统麦克风权限有没有开。");
        }
    }

    int heardLevel = 0;

    void rec_AudioLevel(object s, AudioLevelUpdatedEventArgs e)
    {
        if (e.AudioLevel > heardLevel) heardLevel = e.AudioLevel;
        try
        {
            BeginInvoke((MethodInvoker)delegate
            {
                if (listening && lblState != null) lblState.Text = "正在听你说话（音量 " + e.AudioLevel + "）";
            });
        }
        catch { }
    }

    void rec_SpeechRecognized(object s, SpeechRecognizedEventArgs e)
    {
        string txt = (e.Result != null && e.Result.Text != null) ? e.Result.Text.Trim() : "";
        float conf = (e.Result != null) ? e.Result.Confidence : 0f;

        // 被截成"在""嗯""啊"这种一个字的时候，从备选结果里挑一个更像完整话的
        if (e.Result != null && txt.Length <= 2)
        {
            try
            {
                foreach (var alt in e.Result.Alternates)
                {
                    string at = (alt.Text != null) ? alt.Text.Trim() : "";
                    if (at.Length > txt.Length && alt.Confidence >= 0.1f)
                    {
                        txt = at;
                        conf = alt.Confidence;
                    }
                }
            }
            catch { }
        }

        try
        {
            BeginInvoke((MethodInvoker)delegate
            {
                EndVoice();
                if (txt.Length == 0)
                {
                    if (heardLevel < 15)
                        AppendSys("没听见声音（音量 " + heardLevel + "）。离麦克风近一点，或者把系统里的麦克风增益调大，再点一次。");
                    else
                        AppendSys("听见你出声了，但没听出字。再说一遍？");
                    return;
                }
                // 只剩极短的碎片并且没把握，才丢弃；其它情况一律发出去，宁可按错了让你看得见
                if (conf < 0.12f && txt.Length <= 2)
                {
                    AppendSys("这句没把握（我只抓到“" + txt + "”，音量 " + heardLevel + "）。再说一遍？");
                    return;
                }
                if (conf < 0.35f)
                    AppendSys("（我听到的是：“" + txt + "” —— 不对就再说一遍）");
                input.Text = txt;
                Send();
            });
        }
        catch { }
    }

    void rec_RecognizeCompleted(object s, RecognizeCompletedEventArgs e)
    {
        try
        {
            BeginInvoke((MethodInvoker)delegate { EndVoice(); });
        }
        catch { }
    }

    void EndVoice()
    {
        listening = false;
        if (btnMic != null && !autoPaused)
        {
            btnMic.Text = "🎤 听着呢，直接说话（点这里暂停）";
            btnMic.BackColor = Color.FromArgb(18, 52, 66);
        }
        if (mode == "phone" && lblState != null && clock != null)
            lblState.Text = "通话中 " + (sec / 60).ToString("00") + ":" + (sec % 60).ToString("00");
    }

    void Speak(string a)
    {
        if (mode != "phone" || a == null) return;
        try
        {
            if (tts == null)
            {
                tts = new SpeechSynthesizer();
                tts.Rate = 1;
                try { tts.SelectVoice("Microsoft Huihui Desktop"); } catch { }
                tts.SpeakCompleted += delegate
                {
                    try { BeginInvoke((MethodInvoker)delegate { speaking = false; }); }
                    catch { speaking = false; }
                };
            }
            string clean = a.Replace("*", "").Replace("#", "").Replace("`", "").Replace("\n", " ").Trim();
            if (clean.Length > 0) { speaking = true; tts.SpeakAsync(clean); }
        }
        catch { speaking = false; }
    }

    void Append(string who, string text)
    {
        bool me = who == "你";
        AppendRaw(who + " · " , me ? Color.FromArgb(150, 200, 215) : C_FOAM);
        AppendRaw(text + "\n", me ? Color.FromArgb(225, 238, 242) : Color.White);
        AppendRaw("\n", Color.Transparent);
    }

    void AppendSys(string text)
    {
        AppendRaw(text + "\n\n", Color.FromArgb(120, 150, 160));
    }

    void AppendRaw(string s, Color c)
    {
        log.SelectionStart = log.TextLength;
        log.SelectionLength = 0;
        log.SelectionColor = c;
        log.AppendText(s);
        log.SelectionStart = log.TextLength;
        log.ScrollToCaret();
    }

    static Image RoundAvatar(string path)
    {
        try
        {
            using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read))
            using (Image src = Image.FromStream(fs))
            {
                int side = Math.Min(src.Width, src.Height);
                Bitmap bmp = new Bitmap(96, 96, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.Clear(Color.Transparent);
                    using (GraphicsPath p = new GraphicsPath())
                    {
                        p.AddEllipse(0, 0, 96, 96);
                        g.SetClip(p);
                        g.DrawImage(src, new Rectangle(0, 0, 96, 96),
                            new Rectangle((src.Width - side) / 2, 0, side, side), GraphicsUnit.Pixel);
                    }
                }
                return bmp;
            }
        }
        catch { return null; }
    }
}

// ---------------------------------------------------------------- 语音引擎（带常用词表 + 放慢结束判断）
static class VoiceHelper
{
    public static SpeechRecognitionEngine Create()
    {
        SpeechRecognitionEngine rec = new SpeechRecognitionEngine(new CultureInfo("zh-CN"));

        // 第一件事是"耐心听"：默认说完停 0.15 秒就判结束，"你在吗"常被截成"在"
        rec.InitialSilenceTimeout = TimeSpan.FromSeconds(8);      // 没开口时等 8 秒，不急着放弃
        rec.BabbleTimeout = TimeSpan.FromSeconds(3);              // 说得含糊也别立刻收工
        rec.EndSilenceTimeout = TimeSpan.FromSeconds(1.35);       // 说完后停 1.35 秒才算说完
        rec.EndSilenceTimeoutAmbiguous = TimeSpan.FromSeconds(1.9);

        // 让它学你的口音和用词，越用越准（SAPI 自带的自适应）
        try { rec.UpdateRecognizerSetting("AdaptationOn", 1); } catch { }
        try { rec.UpdateRecognizerSetting("ConfidenceThreshold", "0.30"); } catch { }

        // 常用词表：先把最可能说的词挂上去，短句命中率明显提高
        string[] common = new string[] {
            "你好", "哈喽", "hello", "嗨", "你在吗", "在吗", "在不在", "你是谁", "你叫什么", "你叫什么名字",
            "大肥鱼", "白饭", "吃饭", "吃了吗", "饿", "困", "睡觉", "晚安", "再见", "拜拜",
            "谢谢", "早上好", "晚上好", "今天", "明天", "天气", "好不好", "可以吗", "干什么", "干嘛呢",
            "怎么样", "为什么", "是什么", "有什么", "多少", "几点", "打开", "关掉", "帮我看看", "帮我写",
            "讲一下", "说一下", "解释一下", "翻译一下", "算一下", "查一下", "是不是", "对不对", "我想问"
        };
        Choices words = new Choices(common);
        GrammarBuilder b1 = new GrammarBuilder();
        b1.Append(words);
        Grammar g1 = new Grammar(b1);
        g1.Name = "常用词";
        g1.Weight = 0.4f;
        rec.LoadGrammar(g1);

        DictationGrammar dg = new DictationGrammar();
        dg.Name = "自由说话";
        // 给自由识别喂一点上下文，让它往这些词上靠
        try { dg.SetDictationContext("你好 大肥鱼 白饭 帮我 看看", "你好 你在吗 大肥鱼 白饭 帮我看看 讲一下 翻译 算一下"); } catch { }
        rec.LoadGrammar(dg);

        rec.SetInputToDefaultAudioDevice();
        return rec;
    }
}

// ---------------------------------------------------------------- 设置窗口
class SettingsForm : Form
{
    public SettingsForm(ChatEngine eng)
    {
        Text = "大肥鱼 · 设置";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        ShowInTaskbar = true;
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(24, 40, 52);
        ClientSize = new Size(372, 200);
        Font = new Font("Microsoft YaHei UI", 9.5f);

        Label title = new Label();
        title.Text = "语音通话";
        title.ForeColor = Color.FromArgb(143, 227, 216);
        title.Font = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
        title.AutoSize = true;
        title.Location = new Point(18, 14);
        Controls.Add(title);

        CheckBox chk = new CheckBox();
        chk.Text = "打电话时弹出通话页面";
        chk.ForeColor = Color.White;
        chk.AutoSize = true;
        chk.Location = new Point(20, 48);
        chk.Checked = eng.VoiceWindow;
        Controls.Add(chk);

        Label tip = new Label();
        tip.ForeColor = Color.FromArgb(152, 182, 194);
        tip.Location = new Point(20, 76);
        tip.Size = new Size(330, 46);
        tip.Text = "勾上：打电话会弹出一个通话窗口，能看文字记录。\r\n不勾：不弹窗，识别的话直接以气泡显示，回答照样念出来。";
        Controls.Add(tip);

        Button ok = new Button();
        ok.Text = "保存";
        ok.Location = new Point(196, 152);
        ok.Size = new Size(76, 30);
        ok.FlatStyle = FlatStyle.Flat;
        ok.BackColor = Color.FromArgb(30, 70, 84);
        ok.ForeColor = Color.FromArgb(143, 227, 216);
        ok.FlatAppearance.BorderColor = Color.FromArgb(79, 209, 197);
        ok.Click += delegate { eng.SetVoiceWindow(chk.Checked); Close(); };
        Controls.Add(ok);

        Button cancel = new Button();
        cancel.Text = "取消";
        cancel.Location = new Point(280, 152);
        cancel.Size = new Size(76, 30);
        cancel.FlatStyle = FlatStyle.Flat;
        cancel.BackColor = Color.FromArgb(50, 60, 66);
        cancel.ForeColor = Color.FromArgb(220, 230, 235);
        cancel.FlatAppearance.BorderColor = Color.FromArgb(110, 130, 140);
        cancel.Click += delegate { Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}

// ---------------------------------------------------------------- 本地语音识别（Whisper，免费，准）
static class WhisperAsr
{
    static string _dir;
    // 优先用 exe 同目录下的 DFYASR 文件夹；没有时兼容老用户的 D:\DFYASR
    public static string Dir
    {
        get
        {
            if (_dir != null) return _dir;
            string local = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "DFYASR");
            _dir = (Directory.Exists(local) || !Directory.Exists(@"D:\DFYASR")) ? local : @"D:\DFYASR";
            return _dir;
        }
    }

    public static string ExePath { get { return Dir + @"\whisper-cli.exe"; } }
    public static string ModelPath { get { return Dir + @"\ggml-base.bin"; } }

    public static bool Ready
    {
        get { return File.Exists(ExePath) && File.Exists(ModelPath); }
    }

    // 把一个 wav 转成简体中文
    public static string Transcribe(string wavPath)
    {
        if (!Ready) return "";
        Process p = null;
        try
        {
            string args = "-m \"" + ModelPath + "\" -l zh -nt -t 8 -f \"" + wavPath +
                          "\" --prompt \"以下是普通话的句子，请用简体中文书写。\" --no-prints";
            ProcessStartInfo psi = new ProcessStartInfo(ExePath, args);
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.WorkingDirectory = Dir;
            psi.StandardOutputEncoding = Encoding.UTF8;

            p = Process.Start(psi);
            string outText = p.StandardOutput.ReadToEnd();
            try { p.StandardError.ReadToEnd(); } catch { }
            p.WaitForExit(20000);

            StringBuilder sb = new StringBuilder();
            string[] ls = outText.Split('\n');
            for (int i = 0; i < ls.Length; i++)
            {
                string t = ls[i].Trim();
                if (t.Length == 0) continue;
                if (t.StartsWith("whisper_")) continue;
                if (t.StartsWith("load_backend")) continue;
                if (t.StartsWith("system_info")) continue;
                if (t.StartsWith("read_audio")) continue;
                if (t.StartsWith("main:")) continue;
                sb.Append(t);
            }
            return sb.ToString().Trim();
        }
        catch { return ""; }
        finally
        {
            try { if (p != null) p.Dispose(); } catch { }
        }
    }
}

// ---------------------------------------------------------------- 录音（16k 单声道 16bit，靠音量判断说没说完）
static class MicRec
{
    const int SR = 16000;
    const int VOICE_RMS = 950;      // 超过这个音量算在说话
    const int NOISE_RMS = 300;      // 低于这个算静音底噪
    public static volatile bool Abort = false;   // 挂断时让录音线程收工

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    struct WAVEFORMATEX
    {
        public short wFormatTag;
        public short nChannels;
        public int nSamplesPerSec;
        public int nAvgBytesPerSec;
        public short nBlockAlign;
        public short wBitsPerSample;
        public short cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct WAVEHDR
    {
        public IntPtr lpData;
        public int dwBufferLength;
        public int dwBytesRecorded;
        public IntPtr dwUser;
        public int dwFlags;
        public int dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    [DllImport("winmm.dll")] static extern int waveInOpen(out IntPtr hwi, int id, ref WAVEFORMATEX fmt, IntPtr cb, IntPtr inst, int flags);
    [DllImport("winmm.dll")] static extern int waveInPrepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInUnprepareHeader(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInAddBuffer(IntPtr hwi, IntPtr hdr, int size);
    [DllImport("winmm.dll")] static extern int waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] static extern int waveInClose(IntPtr hwi);

    // 录一句：检测到说话才开始计，静音 silenceMs 后收工
    public static string RecordOnce(string wavPath, int maxSeconds, int silenceMs, out int peak)
    {
        peak = 0;
        IntPtr hwi = IntPtr.Zero, hdrPtr = IntPtr.Zero, dataPtr = IntPtr.Zero;
        int hdrSize = Marshal.SizeOf(typeof(WAVEHDR));
        try
        {
            int bytes = SR * 2 * maxSeconds;
            dataPtr = Marshal.AllocHGlobal(bytes);
            byte[] zero = new byte[bytes];
            Marshal.Copy(zero, 0, dataPtr, bytes);

            WAVEHDR hdr = new WAVEHDR();
            hdr.lpData = dataPtr;
            hdr.dwBufferLength = bytes;
            hdrPtr = Marshal.AllocHGlobal(hdrSize);
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            WAVEFORMATEX fmt = new WAVEFORMATEX();
            fmt.wFormatTag = 1;
            fmt.nChannels = 1;
            fmt.nSamplesPerSec = SR;
            fmt.nAvgBytesPerSec = SR * 2;
            fmt.nBlockAlign = 2;
            fmt.wBitsPerSample = 16;
            fmt.cbSize = 0;

            if (waveInOpen(out hwi, -1, ref fmt, IntPtr.Zero, IntPtr.Zero, 0) != 0) return null;
            waveInPrepareHeader(hwi, hdrPtr, hdrSize);
            waveInAddBuffer(hwi, hdrPtr, hdrSize);
            waveInStart(hwi);

            int t0 = Environment.TickCount;
            int lastVoice = 0;
            bool started = false;
            int recorded = 0;

            while (true)
            {
                Thread.Sleep(120);
                if (Abort) break;
                WAVEHDR cur = (WAVEHDR)Marshal.PtrToStructure(hdrPtr, typeof(WAVEHDR));
                recorded = cur.dwBytesRecorded;
                if (recorded > 6400)
                {
                    int from = recorded - 6400;     // 只看最近 200 毫秒
                    double sum = 0.0;
                    int n = 0, mx = 0;
                    for (int off = from; off + 1 < recorded; off += 2)
                    {
                        short v = Marshal.ReadInt16(dataPtr, off);
                        int av = v < 0 ? -v : v;
                        if (av > mx) mx = av;
                        sum += (double)v * (double)v;
                        n++;
                    }
                    if (mx > peak) peak = mx;
                    double rms = n > 0 ? Math.Sqrt(sum / n) : 0.0;
                    if (rms > VOICE_RMS) { started = true; lastVoice = Environment.TickCount; }
                }
                int now = Environment.TickCount;
                if (started && now - lastVoice > silenceMs) break;
                if (!started && now - t0 > 20000) break;
                if (recorded >= bytes - 2000) break;
            }

            waveInStop(hwi);
            waveInReset(hwi);
            WAVEHDR fin = (WAVEHDR)Marshal.PtrToStructure(hdrPtr, typeof(WAVEHDR));
            recorded = fin.dwBytesRecorded;
            waveInUnprepareHeader(hwi, hdrPtr, hdrSize);
            waveInClose(hwi);
            hwi = IntPtr.Zero;

            if (Abort) return null;
            if (!started || recorded < SR * 2 / 2) return null;     // 没说话 / 太短（<0.5 秒）

            // 末尾把静音尾巴剪掉一点，别让 whisper 听一堆没用的
            int cut = silenceMs * 32;   // 每毫秒 32 字节
            int keep = recorded - cut;
            int minKeep = SR * 2 / 2;
            if (keep < minKeep) keep = minKeep;
            if (keep > recorded) keep = recorded;

            byte[] data = new byte[keep];
            Marshal.Copy(dataPtr, data, 0, keep);
            WriteWav(wavPath, data);
            return wavPath;
        }
        catch { return null; }
        finally
        {
            try { if (hwi != IntPtr.Zero) { waveInReset(hwi); waveInClose(hwi); } } catch { }
            try { if (hdrPtr != IntPtr.Zero) Marshal.FreeHGlobal(hdrPtr); } catch { }
            try { if (dataPtr != IntPtr.Zero) Marshal.FreeHGlobal(dataPtr); } catch { }
        }
    }

    static void WriteWav(string path, byte[] pcm)
    {
        using (FileStream fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (BinaryWriter w = new BinaryWriter(fs))
        {
            w.Write((byte)'R'); w.Write((byte)'I'); w.Write((byte)'F'); w.Write((byte)'F');
            w.Write(pcm.Length + 36);
            w.Write((byte)'W'); w.Write((byte)'A'); w.Write((byte)'V'); w.Write((byte)'E');
            w.Write((byte)'f'); w.Write((byte)'m'); w.Write((byte)'t'); w.Write((byte)' ');
            w.Write(16);
            w.Write((short)1);
            w.Write((short)1);
            w.Write(SR);
            w.Write(SR * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write((byte)'d'); w.Write((byte)'a'); w.Write((byte)'t'); w.Write((byte)'a');
            w.Write(pcm.Length);
            w.Write(pcm);
        }
    }
}

// ---------------------------------------------------------------- 分层窗口（道具共用）
static class Layer
{
    [StructLayout(LayoutKind.Sequential)]
    public struct POINT { public int x; public int y; public POINT(int a, int b) { x = a; y = b; } }
    [StructLayout(LayoutKind.Sequential)]
    public struct SIZE { public int cx; public int cy; public SIZE(int a, int b) { cx = a; cy = b; } }
    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    public struct BLENDFUNCTION { public byte BlendOp; public byte BlendFlags; public byte SourceConstantAlpha; public byte AlphaFormat; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref POINT pptDst, ref SIZE psize,
        IntPtr hdcSrc, ref POINT pptSrc, uint crKey, ref BLENDFUNCTION pblend, uint dwFlags);
    [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hWnd);
    [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hDC);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr hdc, IntPtr h);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr hObject);

    const uint ULW_ALPHA = 2;
    const byte AC_SRC_ALPHA = 1;

    public static void Push(IntPtr hwnd, Bitmap bmp, int x, int y)
    {
        IntPtr screenDc = GetDC(IntPtr.Zero);
        IntPtr memDc = CreateCompatibleDC(screenDc);
        IntPtr hBitmap = bmp.GetHbitmap(Color.FromArgb(0));
        IntPtr old = SelectObject(memDc, hBitmap);
        try
        {
            POINT dst = new POINT(x, y);
            SIZE size = new SIZE(bmp.Width, bmp.Height);
            POINT src = new POINT(0, 0);
            BLENDFUNCTION bf = new BLENDFUNCTION();
            bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = AC_SRC_ALPHA;
            UpdateLayeredWindow(hwnd, screenDc, ref dst, ref size, memDc, ref src, 0, ref bf, ULW_ALPHA);
        }
        finally
        {
            SelectObject(memDc, old);
            DeleteObject(hBitmap);
            DeleteDC(memDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }
}

// ---------------------------------------------------------------- 道具：电饭煲 / 米袋 / 碗
class PropForm : Form
{
    public int Kind;        // 1 电饭煲 2 米袋 3 碗
    public bool Full;       // 碗里有没有饭
    public bool Cooking;    // 锅在煮
    public bool Done;       // 煮好了
    public Color DishColor = Color.FromArgb(255, 246, 219);   // 碗里盛的是什么菜，颜色跟着变

    Bitmap bmp;
    Graphics bg;
    System.Windows.Forms.Timer tick;
    Font fRice;

    public PropForm(int kind)
    {
        Kind = kind;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;

        int w = 104, h = 104;
        if (kind == 2) { w = 96; h = 116; }
        if (kind == 3) { w = 80; h = 62; }
        Size = new Size(w, h);
        bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        bg = Graphics.FromImage(bmp);
        fRice = new Font("Microsoft YaHei", 22f, FontStyle.Bold);

        // 只有电饭煲需要动（蒸汽、灯闪），碗和米袋是静态的，不吃 CPU
        if (kind == 1)
        {
            tick = new System.Windows.Forms.Timer();
            tick.Interval = 90;
            tick.Tick += delegate { Repaint(); };
            tick.Start();
        }

        // 碗要点穿，别挡鼠标
        if (kind == 3) { }
        else
        {
            ContextMenuStrip cm = new ContextMenuStrip();
            cm.Items.Add("收走").Click += delegate { Close(); };
            ContextMenuStrip = cm;
        }
    }

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= 0x00080000;   // WS_EX_LAYERED
            cp.ExStyle |= 0x00000080;   // WS_EX_TOOLWINDOW
            if (Kind == 3) cp.ExStyle |= 0x00000020;   // WS_EX_TRANSPARENT：碗挡住鼠标也不碍事
            return cp;
        }
    }

    protected override void OnPaintBackground(PaintEventArgs e) { }
    protected override void OnPaint(PaintEventArgs e) { }

    public void ShowAt(int x, int y)
    {
        Location = new Point(x, y);
        Show();
        TopMost = true;
        Repaint();
    }

    public void SetPos(int x, int y)
    {
        if (Left == x && Top == y) return;
        Location = new Point(x, y);
        if (bmp != null && IsHandleCreated) Layer.Push(Handle, bmp, x, y);
    }

    public void Repaint()
    {
        if (!IsHandleCreated) return;
        try
        {
            bg.Clear(Color.Transparent);
            bg.SmoothingMode = SmoothingMode.AntiAlias;
            double now = Environment.TickCount;
            if (Kind == 1) DrawPot(now);
            else if (Kind == 2) DrawSack();
            else DrawBowl();
            Layer.Push(Handle, bmp, Left, Top);
        }
        catch { }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { if (tick != null) tick.Stop(); } catch { }
        try { fRice.Dispose(); } catch { }
        try { bg.Dispose(); } catch { }
        try { bmp.Dispose(); } catch { }
        base.OnFormClosed(e);
    }

    static void RoundRect(Graphics g, Brush b, Pen p, Rectangle r, int rad)
    {
        GraphicsPath path = new GraphicsPath();
        int d = rad * 2;
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        if (b != null) g.FillPath(b, path);
        if (p != null) g.DrawPath(p, path);
        path.Dispose();
    }

    void DrawPot(double now)
    {
        int w = bmp.Width, h = bmp.Height;
        using (SolidBrush sh = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            bg.FillEllipse(sh, 12, h - 18, w - 24, 14);

        // 锅身
        using (SolidBrush body = new SolidBrush(Color.FromArgb(247, 245, 239)))
        using (Pen ln = new Pen(Color.FromArgb(196, 190, 178), 1.6f))
            RoundRect(bg, body, ln, new Rectangle(12, 46, w - 24, 42), 10);

        // 盖子
        using (SolidBrush lid = new SolidBrush(Color.FromArgb(253, 252, 249)))
        using (Pen ln = new Pen(Color.FromArgb(196, 190, 178), 1.6f))
        {
            bg.FillEllipse(lid, 10, 32, w - 20, 26);
            bg.DrawEllipse(ln, 10, 32, w - 20, 26);
        }
        // 把手
        using (SolidBrush hb = new SolidBrush(Color.FromArgb(228, 224, 214)))
        using (Pen ln = new Pen(Color.FromArgb(196, 190, 178), 1.2f))
            RoundRect(bg, hb, ln, new Rectangle(w / 2 - 12, 24, 24, 12), 5);

        // 面板 + 指示灯
        using (SolidBrush panel = new SolidBrush(Color.FromArgb(98, 102, 106)))
            bg.FillRectangle(panel, 24, 62, w - 48, 18);
        Color lamp;
        if (Done) lamp = Color.FromArgb(86, 202, 116);
        else if (Cooking) lamp = (((int)(now / 380)) % 2 == 0) ? Color.FromArgb(255, 126, 96) : Color.FromArgb(128, 62, 50);
        else lamp = Color.FromArgb(96, 92, 88);
        using (SolidBrush lb = new SolidBrush(lamp))
            bg.FillEllipse(lb, 30, 66, 10, 10);

        // 蒸汽：三缕往上飘，纯计算，不带图
        if (Cooking)
        {
            for (int i = 0; i < 3; i++)
            {
                double ph = now / 1000.0 * 2.2 + i * 2.1;
                int sx = w / 2 - 18 + i * 14 + (int)(Math.Sin(ph) * 5);
                int sy = 24 - (int)(Math.Abs(Math.Sin(ph)) * 18);
                int rr = 9 + i * 2;
                using (SolidBrush sm = new SolidBrush(Color.FromArgb(58 - i * 14, 255, 255, 255)))
                    bg.FillEllipse(sm, sx, sy, rr, rr);
            }
        }
        else if (Done)
        {
            using (SolidBrush sm = new SolidBrush(Color.FromArgb(40, 255, 255, 255)))
                bg.FillEllipse(sm, w / 2 - 8, 16, 16, 12);
        }
    }

    void DrawSack()
    {
        int w = bmp.Width, h = bmp.Height;
        using (SolidBrush sh = new SolidBrush(Color.FromArgb(46, 0, 0, 0)))
            bg.FillEllipse(sh, 10, h - 16, w - 20, 13);

        // 袋身
        using (SolidBrush bag = new SolidBrush(Color.FromArgb(250, 246, 233)))
        using (Pen ln = new Pen(Color.FromArgb(214, 204, 182), 1.6f))
            RoundRect(bg, bag, ln, new Rectangle(12, 36, w - 24, h - 54), 14);

        // 扎口
        using (SolidBrush top = new SolidBrush(Color.FromArgb(240, 234, 216)))
        using (Pen ln = new Pen(Color.FromArgb(214, 204, 182), 1.4f))
            RoundRect(bg, top, ln, new Rectangle(w / 2 - 16, 24, 32, 18), 6);

        // “米”
        using (SolidBrush tx = new SolidBrush(Color.FromArgb(150, 108, 58)))
            bg.DrawString("米", fRice, tx, new PointF(w / 2 - 20, h / 2 - 24));

        // 几个米粒
        using (SolidBrush grain = new SolidBrush(Color.FromArgb(255, 249, 230)))
        using (Pen gln = new Pen(Color.FromArgb(224, 212, 186), 1f))
        {
            for (int i = 0; i < 5; i++)
            {
                int gx = 20 + (i * 13) % (w - 40);
                int gy = h - 34 - (i % 3) * 6;
                bg.FillEllipse(grain, gx, gy, 7, 4);
                bg.DrawEllipse(gln, gx, gy, 7, 4);
            }
        }
    }

    void DrawBowl()
    {
        int w = bmp.Width, h = bmp.Height;
        using (SolidBrush sh = new SolidBrush(Color.FromArgb(52, 0, 0, 0)))
            bg.FillEllipse(sh, 10, h - 12, w - 20, 10);

        // 碗身（口大底小）
        GraphicsPath path = new GraphicsPath();
        path.AddEllipse(4, 6, w - 8, 26);
        path.AddEllipse(14, 16, w - 28, 32);
        using (SolidBrush white = new SolidBrush(Color.FromArgb(255, 255, 255)))
        using (Pen ln = new Pen(Color.FromArgb(206, 210, 214), 1.4f))
        {
            bg.FillPath(white, path);
            bg.DrawPath(ln, path);
        }
        path.Dispose();
        // 碗底圈
        using (SolidBrush baseC = new SolidBrush(Color.FromArgb(240, 242, 244)))
        using (Pen ln = new Pen(Color.FromArgb(206, 210, 214), 1.2f))
            bg.FillEllipse(baseC, w / 2 - 12, h - 16, 24, 9);

        if (Full)
        {
            // 米饭堆
            using (SolidBrush rice = new SolidBrush(DishColor))
            using (Pen ln = new Pen(Color.FromArgb(232, 214, 178), 1.2f))
            {
                bg.FillEllipse(rice, 10, 4, w - 20, 22);
                bg.DrawEllipse(ln, 10, 4, w - 20, 22);
            }
            using (SolidBrush grain = new SolidBrush(Color.FromArgb(255, 253, 244)))
            {
                for (int i = 0; i < 8; i++)
                    bg.FillEllipse(grain, 18 + (i * 9) % (w - 36), 8 + (i % 3) * 4, 5, 3);
            }
        }
        else
        {
            // 空碗里一点阴影
            using (SolidBrush inC = new SolidBrush(Color.FromArgb(28, 0, 0, 0)))
                bg.FillEllipse(inC, 12, 12, w - 24, 14);
        }
    }
}

// ---------------------------------------------------------------- 大肥鱼的小屋
class HouseForm : Form
{
    string dir;
    Bitmap petImg;
    Bitmap houseImg;
    Font fTitle, fNote, fLine;
    string line = "";
    Rectangle petRect;
    int memCount = 0;
    System.Windows.Forms.Timer lineTimer;
    Random rnd = new Random();
    string[] lines = {
        "欢迎来我家，地方不大，白饭管够",
        "这个灶是我自己搭的，勉强能用",
        "床有点塌，但我睡得挺香",
        "墙上那张是摸鱼许可证，正经批过的",
        "你要喝水吗？只有凉水",
        "别站门口，进来坐，地上有垫子",
        "窗外的光正好，适合发呆",
        "别碰那个锅，还在保温"
    };

    public HouseForm(string dir)
    {
        this.dir = dir;
        Text = "大肥鱼的小屋";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(600, 420);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(252, 246, 235);

        try
        {
            using (FileStream fs = new FileStream(Path.Combine(dir, "assets", "base.png"), FileMode.Open, FileAccess.Read))
            using (Image raw = Image.FromStream(fs))
            {
                int hh = 300;
                int ww = (int)(hh * (float)raw.Width / raw.Height);
                petImg = new Bitmap(ww, hh, PixelFormat.Format32bppArgb);
                using (Graphics g = Graphics.FromImage(petImg))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.Clear(Color.Transparent);
                    g.DrawImage(raw, new Rectangle(0, 0, ww, hh));
                }
            }
        }
        catch { petImg = null; }

        // 小屋就是一张图：assets\house.png 铺满窗口
        try
        {
            string hp = Path.Combine(dir, "assets", "house.png");
            if (File.Exists(hp))
            {
                using (FileStream fs2 = new FileStream(hp, FileMode.Open, FileAccess.Read))
                using (Image raw2 = Image.FromStream(fs2))
                {
                    houseImg = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppArgb);
                    using (Graphics g2 = Graphics.FromImage(houseImg))
                    {
                        g2.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        g2.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        g2.Clear(Color.FromArgb(252, 246, 235));
                        g2.DrawImage(raw2, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height));
                    }
                }
            }
        }
        catch { houseImg = null; }

        fTitle = new Font("Microsoft YaHei UI", 11f, FontStyle.Bold);
        fNote = new Font("Microsoft YaHei UI", 8.5f);
        fLine = new Font("Microsoft YaHei UI", 10f);

        lineTimer = new System.Windows.Forms.Timer();
        lineTimer.Interval = 3400;
        lineTimer.Tick += delegate { lineTimer.Stop(); line = ""; Invalidate(); };

        memCount = CountMemory(dir);

        // 点哪儿说哪儿的话，鼠标停在能点的地方变小手
        MouseDown += delegate(object s, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;   // 右键留给菜单
            line = SayAt(e.Location);
            Invalidate();
            lineTimer.Stop();
            lineTimer.Start();
        };
        MouseMove += delegate(object s, MouseEventArgs e)
        {
            Cursor = HitSomething(e.Location) ? Cursors.Hand : Cursors.Default;
        };

        // 右键：她在屋里，可以让她回桌面
        ContextMenuStrip cm = new ContextMenuStrip();
        cm.Font = new Font("Microsoft YaHei UI", 9.5f);
        ToolStripMenuItem backItem = new ToolStripMenuItem("让她回桌面");
        backItem.Click += delegate { Close(); };
        cm.Items.Add(backItem);
        ToolStripMenuItem sayItem = new ToolStripMenuItem("说句话");
        sayItem.Click += delegate
        {
            line = lines[rnd.Next(lines.Length)];
            Invalidate();
            lineTimer.Stop();
            lineTimer.Start();
        };
        cm.Items.Add(sayItem);
        ToolStripMenuItem kitchenItem = new ToolStripMenuItem("去厨房");
        kitchenItem.Click += delegate { new KitchenForm(dir).Show(); };
        cm.Items.Add(kitchenItem);
        ContextMenuStrip = cm;

        // 进屋第一句
        line = "我回来啦，屋里比桌面舒服";
        lineTimer.Start();
    }

    int CountMemory(string dir)
    {
        try
        {
            string f = Path.Combine(dir, "memory.txt");
            if (!File.Exists(f)) return 0;
            string[] ls = File.ReadAllLines(f);
            int n = 0;
            for (int i = 0; i < ls.Length; i++)
            {
                string s = ls[i].Trim();
                if (s.Length == 0 || s.StartsWith("#")) continue;
                n++;
            }
            return n;
        }
        catch { return 0; }
    }

    bool HitSomething(Point p)
    {
        if (petRect.Width > 0 && petRect.Contains(p)) return true;        // 她本人
        if (new Rectangle(285, 15, 185, 160).Contains(p)) return true;    // 窗
        if (new Rectangle(0, 150, 185, 160).Contains(p)) return true;     // 床
        if (new Rectangle(455, 250, 145, 135).Contains(p)) return true;   // 桌 + 锅
        if (new Rectangle(175, 300, 255, 100).Contains(p)) return true;   // 地毯
        if (new Rectangle(115, 55, 65, 65).Contains(p)) return true;      // 相框
        if (new Rectangle(245, 0, 115, 70).Contains(p)) return true;      // 吊灯
        return false;
    }

    string SayAt(Point p)
    {
        if (petRect.Width > 0 && petRect.Contains(p)) return "摸我头干嘛……手拿开";
        if (new Rectangle(285, 15, 185, 160).Contains(p)) return "外面风挺大，窗户就别开了";
        if (new Rectangle(0, 150, 185, 160).Contains(p)) return "床垫我自己缝的，塌一点但睡得香";
        if (new Rectangle(455, 250, 145, 135).Contains(p)) return "锅里还有半锅，别动，那是明天的";
        if (new Rectangle(175, 300, 255, 100).Contains(p)) return "地上有垫子，随便坐";
        if (new Rectangle(115, 55, 65, 65).Contains(p)) return "那画我挂了很久了，一直没换";
        if (new Rectangle(245, 0, 115, 70).Contains(p)) return "灯就这么亮着，我忘了关";
        return lines[rnd.Next(lines.Length)];
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

        int w = ClientSize.Width, h = ClientSize.Height;

        // 小屋就是这一张图
        if (houseImg != null) g.DrawImage(houseImg, 0, 0, w, h);
        else
        {
            using (SolidBrush wall = new SolidBrush(Color.FromArgb(252, 246, 235))) g.FillRectangle(wall, 0, 0, w, h);
        }

        // 她本人站在屋里，脚踩在地板上
        int footY = (int)(h * 0.89);
        if (petImg != null)
        {
            int ph = (int)(h * 0.68);
            int pw = (int)(ph * (float)petImg.Width / petImg.Height);
            petRect = new Rectangle((w - pw) / 2, footY - ph, pw, ph);
            using (SolidBrush shd = new SolidBrush(Color.FromArgb(90, 0, 0, 0)))
                g.FillEllipse(shd, petRect.X + pw / 4, petRect.Bottom - 6, pw / 2, 16);
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(petImg, petRect);
        }
        else petRect = new Rectangle(w / 2 - 80, footY - 200, 160, 200);

        // 气泡
        if (line.Length > 0)
        {
            SizeF sz = g.MeasureString(line, fLine, 300);
            int bw = (int)sz.Width + 24, bh = (int)sz.Height + 16;
            int bx = petRect.X + petRect.Width / 2 - bw / 2;
            int by = petRect.Y - bh - 10;
            if (bx < 8) bx = 8;
            if (bx + bw > w - 8) bx = w - 8 - bw;
            if (by < 8) by = 8;
            using (SolidBrush bb = new SolidBrush(Color.FromArgb(248, 255, 255, 255))) g.FillRectangle(bb, bx, by, bw, bh);
            using (Pen bp = new Pen(Color.FromArgb(222, 214, 200), 1.2f)) g.DrawRectangle(bp, bx, by, bw, bh);
            using (SolidBrush tx = new SolidBrush(Color.FromArgb(70, 60, 50))) g.DrawString(line, fLine, tx, new RectangleF(bx + 12, by + 8, bw - 24, bh - 16));
        }

        // 底栏
        using (SolidBrush note = new SolidBrush(Color.FromArgb(120, 130, 150)))
            g.DrawString("她记得 " + memCount + " 件事　·　点窗、床、锅、地毯、她本人她都会应一句　·　右键让她回桌面", fNote, note, new PointF(12, h - 24));
    }
}

// 开机字条：一张便签，从屏幕右下角冒出来，几秒后自己消失
class NoteForm : Form
{
    string text;
    string title = "大肥鱼留的条子";
    Font f, f2;
    System.Windows.Forms.Timer t;
    int life = 0;
    int lifeLimit = 9000;   // 0 = 不自动关，等人点

    protected override bool ShowWithoutActivation { get { return true; } }

    public NoteForm(string s, int lifeLimitMs = 9000, string head = "大肥鱼留的条子")
    {
        text = s;
        lifeLimit = lifeLimitMs;
        if (head.Length > 0) title = head;
        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        DoubleBuffered = true;
        f = new Font("Microsoft YaHei UI", 11f);
        f2 = new Font("Microsoft YaHei UI", 8.5f);
        Size sz = new Size(300, 150);
        if (text.Length > 22) sz = new Size(340, 190);
        ClientSize = sz;
        BackColor = Color.FromArgb(255, 250, 224);
        StartPosition = FormStartPosition.Manual;      // 不设这个，Location 会被系统默认位置顶掉
        Rectangle wa = Screen.PrimaryScreen.WorkingArea;
        Location = new Point(wa.Right - sz.Width - 230, wa.Bottom - sz.Height - 24);   // 靠右下但让开站在那儿的她

        t = new System.Windows.Forms.Timer();
        t.Interval = 500;
        t.Tick += delegate
        {
            life += 500;
            if (lifeLimit > 0 && life >= lifeLimit) { t.Stop(); Close(); }
            else if (lifeLimit > 0 && life >= lifeLimit - 1500) Opacity = Math.Max(0.35, (lifeLimit - life) / 1500.0);
        };
        if (lifeLimit > 0) t.Start();
        Click += delegate { Close(); };
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;

        using (SolidBrush tape = new SolidBrush(Color.FromArgb(255, 206, 132))) g.FillRectangle(tape, 0, 0, w - 1, 26);
        using (Pen edge = new Pen(Color.FromArgb(226, 210, 168))) g.DrawRectangle(edge, 0, 0, w - 1, h - 1);
        using (SolidBrush tk = new SolidBrush(Color.FromArgb(150, 100, 40))) g.DrawString(title, f2, tk, new PointF(12, 5));
        using (SolidBrush tx = new SolidBrush(Color.FromArgb(88, 70, 46)))
            g.DrawString(text, f, tx, new RectangleF(16, 40, w - 32, h - 60));
        using (SolidBrush tip = new SolidBrush(Color.FromArgb(170, 150, 120))) g.DrawString("点一下收起来", f2, tip, new PointF(w - 84, h - 22));
    }
}

// 小输入框：生日、称呼、字条都用它
class AskForm : Form
{
    public string Value = "";
    TextBox tb;

    public AskForm(string title, string hint, string def)
    {
        Text = title;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        TopMost = true;
        ClientSize = new Size(380, 140);
        BackColor = Color.FromArgb(252, 250, 245);
        Font = new Font("Microsoft YaHei UI", 9.5f);

        Label lb = new Label();
        lb.Text = hint;
        lb.Location = new Point(16, 14);
        lb.Size = new Size(348, 34);
        Controls.Add(lb);

        tb = new TextBox();
        tb.Text = def;
        tb.Location = new Point(16, 52);
        tb.Size = new Size(344, 26);
        Controls.Add(tb);

        Button ok = new Button();
        ok.Text = "好";
        ok.Location = new Point(196, 92);
        ok.Size = new Size(78, 30);
        ok.Click += delegate { Value = tb.Text.Trim(); DialogResult = DialogResult.OK; Close(); };
        Controls.Add(ok);

        Button no = new Button();
        no.Text = "算了";
        no.Location = new Point(282, 92);
        no.Size = new Size(78, 30);
        no.Click += delegate { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(no);

        AcceptButton = ok;
        CancelButton = no;
    }
}

// ==================== 农场（种番茄，点一下摘一个） ====================
class FarmForm : Form
{
    string dir;
    bool[] picked = new bool[8];
    Font fTitle, fTip, fNum;
    string tip = "";
    System.Windows.Forms.Timer tipTimer;
    Point hover = new Point(-999, -999);
    int[] plantX = { 100, 240, 380, 520 };
    const int GY = 258;

    public FarmForm(string dir)
    {
        this.dir = dir;
        Text = "大肥鱼的农场";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(620, 420);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(205, 231, 250);

        fTitle = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        fTip = new Font("Microsoft YaHei UI", 9f);
        fNum = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);

        tipTimer = new System.Windows.Forms.Timer();
        tipTimer.Interval = 3600;
        tipTimer.Tick += (s, e) => { tipTimer.Stop(); tip = ""; Invalidate(); };

        MouseMove += (s, e) =>
        {
            hover = e.Location;
            Cursor = TomatoIndexAt(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
            Invalidate();
        };
        MouseLeave += (s, e) => { hover = new Point(-999, -999); Invalidate(); };
        MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            int idx = TomatoIndexAt(e.Location);
            if (idx < 0) return;
            picked[idx] = true;
            AddStock(1);
            tip = "摘下一个番茄。篮子里的番茄：" + ReadStock() + " 个";
            tipTimer.Stop(); tipTimer.Start();
            Invalidate();
        };

        ContextMenuStrip cm = new ContextMenuStrip();
        cm.Font = new Font("Microsoft YaHei UI", 9.5f);
        ToolStripMenuItem again = new ToolStripMenuItem("再种一茬");
        again.Click += (s, e) =>
        {
            for (int i = 0; i < picked.Length; i++) picked[i] = false;
            tip = "浇了点水，又长满了";
            tipTimer.Stop(); tipTimer.Start(); Invalidate();
        };
        cm.Items.Add(again);
        ToolStripMenuItem clearItem = new ToolStripMenuItem("清空篮子");
        clearItem.Click += (s, e) => { SetStock(0); tip = "篮子空了"; tipTimer.Stop(); tipTimer.Start(); Invalidate(); };
        cm.Items.Add(clearItem);
        ContextMenuStrip = cm;
    }

    Point TomatoCenter(int i)
    {
        int plant = i / 2, k = i % 2;
        return new Point(plantX[plant] + (k == 0 ? -17 : 19), GY - (k == 0 ? 46 : 74));
    }

    int TomatoIndexAt(Point p)
    {
        for (int i = 0; i < 8; i++)
        {
            if (picked[i]) continue;
            Point c = TomatoCenter(i);
            int dx = p.X - c.X, dy = p.Y - c.Y;
            if (dx * dx + dy * dy <= 19 * 19) return i;
        }
        return -1;
    }

    int ReadStock()
    {
        try
        {
            string f = Path.Combine(dir, "farm.txt");
            if (!File.Exists(f)) return 0;
            string[] ls = File.ReadAllLines(f);
            for (int i = 0; i < ls.Length; i++)
            {
                string s = ls[i].Trim();
                int eq = s.IndexOf('=');
                if (eq > 0 && s.Substring(0, eq).Trim().ToLower() == "tomato")
                {
                    int v;
                    if (int.TryParse(s.Substring(eq + 1).Trim(), out v)) return v;
                }
            }
        }
        catch { }
        return 0;
    }

    void SetStock(int v)
    {
        try { File.WriteAllText(Path.Combine(dir, "farm.txt"), "tomato=" + v + Environment.NewLine); }
        catch { }
    }

    void AddStock(int d) { SetStock(ReadStock() + d); }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        int w = ClientSize.Width, h = ClientSize.Height;

        using (LinearGradientBrush sky = new LinearGradientBrush(new Rectangle(0, 0, w, GY + 30), Color.FromArgb(176, 214, 246), Color.FromArgb(236, 246, 219), LinearGradientMode.Vertical))
            g.FillRectangle(sky, 0, 0, w, GY + 30);

        using (SolidBrush cloud = new SolidBrush(Color.FromArgb(150, 255, 255, 255)))
        {
            g.FillEllipse(cloud, 70, 40, 92, 34);
            g.FillEllipse(cloud, 110, 26, 70, 34);
            g.FillEllipse(cloud, 430, 62, 100, 32);
            g.FillEllipse(cloud, 462, 48, 66, 32);
        }

        using (SolidBrush soil = new SolidBrush(Color.FromArgb(154, 112, 74)))
            g.FillRectangle(soil, 0, GY, w, h - GY);
        using (SolidBrush soil2 = new SolidBrush(Color.FromArgb(136, 98, 62)))
            g.FillRectangle(soil2, 0, GY, w, 9);

        for (int plant = 0; plant < plantX.Length; plant++)
        {
            int bx = plantX[plant];
            using (Pen stem = new Pen(Color.FromArgb(70, 132, 62), 5f))
                g.DrawLine(stem, bx, GY, bx, GY - 84);
            using (SolidBrush leaf = new SolidBrush(Color.FromArgb(94, 158, 74)))
            {
                g.FillEllipse(leaf, bx - 36, GY - 54, 36, 17);
                g.FillEllipse(leaf, bx + 2, GY - 70, 36, 17);
                g.FillEllipse(leaf, bx - 26, GY - 84, 30, 15);
            }
            for (int k = 0; k < 2; k++)
            {
                int i = plant * 2 + k;
                if (picked[i]) continue;
                Point c = TomatoCenter(i);
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(226, 76, 62)))
                    g.FillEllipse(tb, c.X - 17, c.Y - 17, 34, 34);
                using (SolidBrush hi = new SolidBrush(Color.FromArgb(110, 255, 226, 210)))
                    g.FillEllipse(hi, c.X - 10, c.Y - 12, 13, 10);
                using (SolidBrush cal = new SolidBrush(Color.FromArgb(80, 140, 66)))
                    g.FillEllipse(cal, c.X - 7, c.Y - 21, 14, 8);
                if (hover.X != -999 && Math.Abs(hover.X - c.X) < 20 && Math.Abs(hover.Y - c.Y) < 20)
                {
                    using (Pen hl = new Pen(Color.FromArgb(255, 255, 255), 2f))
                        g.DrawEllipse(hl, c.X - 19, c.Y - 19, 38, 38);
                }
            }
        }

        int stock = ReadStock();
        using (SolidBrush bk = new SolidBrush(Color.FromArgb(214, 176, 116)))
        using (Pen bk2 = new Pen(Color.FromArgb(168, 132, 80), 2f))
        {
            g.FillRectangle(bk, w - 196, h - 104, 156, 68);
            g.DrawRectangle(bk2, w - 196, h - 104, 156, 68);
            g.DrawLine(bk2, w - 196, h - 78, w - 40, h - 78);
        }
        using (SolidBrush tf = new SolidBrush(Color.FromArgb(70, 44, 24)))
            g.DrawString("篮子里的番茄：" + stock + " 个", fNum, tf, (float)(w - 190), (float)(h - 98));
        using (SolidBrush tf2 = new SolidBrush(Color.FromArgb(92, 66, 40)))
            g.DrawString("点番茄，摘一个", fTip, tf2, (float)(w - 190), (float)(h - 72));

        using (SolidBrush ttl = new SolidBrush(Color.FromArgb(58, 78, 62)))
            g.DrawString("大肥鱼的农场", fTitle, ttl, 18f, 14f);

        if (tip.Length > 0)
        {
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(250, 252, 250)))
            using (Pen tp = new Pen(Color.FromArgb(180, 200, 186), 1.2f))
            using (SolidBrush tt = new SolidBrush(Color.FromArgb(52, 60, 52)))
            {
                SizeF sz = g.MeasureString(tip, fTip);
                Rectangle r = new Rectangle(18, GY - 140, (int)sz.Width + 24, (int)sz.Height + 14);
                g.FillRectangle(tb, r);
                g.DrawRectangle(tp, r);
                g.DrawString(tip, fTip, tt, (float)(r.X + 12), (float)(r.Y + 7));
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { tipTimer.Stop(); } catch { }
        try { fTitle.Dispose(); fTip.Dispose(); fNum.Dispose(); } catch { }
        base.OnFormClosed(e);
    }
}

// ==================== 厨房：番茄 + 鸡蛋 = 番茄炒蛋 ====================
class KitchenForm : Form
{
    string dir;
    string hand = "";              // "" / egg / tomato / chunk
    bool eggCracked = false;
    bool boardTomato = false;
    bool boardChopped = false;
    bool panEgg = false;
    bool panTomato = false;
    bool cooking = false;
    bool dishDone = false;
    bool potScraped = false;       // 锅里的菜倒进碗里了
    bool bowlHasDish = false;      // 碗里已经有菜
    int chopCount = 0;
    double cookStart = 0;
    string tip = "左边篮子里是农场摘的番茄，右边桶里有鸡蛋";
    Font fTitle, fTip, fNum;
    System.Windows.Forms.Timer tickFull;
    Point cursor = new Point(-999, -999);

    Rectangle basketRect = new Rectangle(40, 56, 150, 92);
    Rectangle boardRect = new Rectangle(40, 250, 172, 122);
    Rectangle panRect = new Rectangle(232, 258, 196, 118);
    Rectangle bucketRect = new Rectangle(452, 244, 156, 136);
    Rectangle bowlRect = new Rectangle(104, 296, 72, 62);   // 炒好后摆在菜板上的碗

    public KitchenForm(string dir)
    {
        this.dir = dir;
        Text = "大肥鱼的厨房";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 420);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(247, 238, 224);

        fTitle = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        fTip = new Font("Microsoft YaHei UI", 9f);
        fNum = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);

        // 第一次进厨房，桶里先给 3 个蛋
        if (!HasKey("egg")) SetFarm("egg", 3);

        tickFull = new System.Windows.Forms.Timer();
        tickFull.Interval = 120;
        tickFull.Tick += (s, e) =>
        {
            if (!cooking) return;
            if (Environment.TickCount - cookStart > 7000)
            {
                cooking = false; dishDone = true;
                panEgg = false; panTomato = false;
                WriteCfg("dish", "番茄炒蛋");
                tip = "炒好了！一碗番茄炒鸡蛋，端去盛饭吧";
            }
            Invalidate();
        };
        tickFull.Start();

        MouseMove += (s, e) => { cursor = e.Location; if (hand != "") Invalidate(); };
        MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            Point p = e.Location;

            if (hand == "")
            {
                if (basketRect.Contains(p))
                {
                    int n = ReadFarm("tomato");
                    if (n > 0) { SetFarm("tomato", n - 1); hand = "tomato"; tip = "拿起一个番茄"; }
                    else tip = "篮子里没番茄了，去农场摘";
                    Invalidate(); return;
                }
                if (bucketRect.Contains(p))
                {
                    int n = ReadFarm("egg");
                    if (n > 0) { SetFarm("egg", n - 1); hand = "egg"; eggCracked = false; tip = "拿起一个鸡蛋"; }
                    else tip = "桶里没鸡蛋了";
                    Invalidate(); return;
                }
                if (boardTomato && !boardChopped && boardRect.Contains(p))
                {
                    chopCount++;
                    if (chopCount >= 2) { boardChopped = true; tip = "切好了，一板番茄块"; }
                    else tip = "再点一下，切碎一点";
                    Invalidate(); return;
                }
                if (boardChopped && boardRect.Contains(p))
                {
                    boardChopped = false; boardTomato = false; hand = "chunk"; chopCount = 0;
                    tip = "拿起一板番茄块"; Invalidate(); return;
                }
                if (dishDone && bowlRect.Contains(p))
                {
                    if (!potScraped) { tip = "锅里还有菜，先点一下锅"; Invalidate(); return; }
                    bowlHasDish = true;
                    string dn = ReadCfg("dish");
                    if (dn.Length == 0) dn = "番茄炒蛋";
                    if (MessageBox.Show("这碗「" + dn + "」端到餐桌上去？", "上菜", MessageBoxButtons.OKCancel) == DialogResult.OK)
                    {
                        WriteCfg("table_dish", dn);
                        WriteCfg("table_served", "0");
                        tip = "端过去了——右键大肥鱼选「去餐桌」";
                        MessageBox.Show("菜已经放在餐桌边了。\n右键大肥鱼 → 「去餐桌」，把菜摆上桌，再摇铃叫她。", "上菜");
                        Close();
                        return;
                    }
                    tip = "那先放着";
                    Invalidate(); return;
                }
                if (dishDone && panRect.Contains(p))
                {
                    if (potScraped) { tip = "锅刮干净了，去点菜板上那只碗"; Invalidate(); return; }
                    potScraped = true;
                    tip = "倒进碗里了，点一下碗";
                    Invalidate(); return;
                }
                if (panRect.Contains(p)) { tip = "锅是空的，先往里放东西"; Invalidate(); return; }
                tip = "点篮子拿番茄，点桶拿鸡蛋";
                Invalidate(); return;
            }

            if (hand == "egg")
            {
                if (panRect.Contains(p))
                {
                    panEgg = true; hand = ""; eggCracked = false;
                    tip = "鸡蛋打进锅里了";
                    if (panTomato) StartCook();
                    Invalidate(); return;
                }
                if (!eggCracked)
                {
                    eggCracked = true;
                    tip = "咔——蛋壳裂了一点点";
                }
                else tip = "壳已经裂了，去锅上磕一下";
                Invalidate(); return;
            }

            if (hand == "tomato")
            {
                if (boardRect.Contains(p))
                {
                    boardTomato = true; hand = ""; chopCount = 0;
                    tip = "番茄上了菜板，点它两下切块";
                    Invalidate(); return;
                }
                if (panRect.Contains(p))
                {
                    panTomato = true; hand = "";
                    tip = "整个番茄丢进锅里了";
                    if (panEgg) StartCook();
                    Invalidate(); return;
                }
                tip = "把番茄放到菜板，或者丢进锅里";
                Invalidate(); return;
            }

            if (hand == "chunk")
            {
                if (panRect.Contains(p))
                {
                    panTomato = true; hand = "";
                    tip = "番茄块倒进锅里了";
                    if (panEgg) StartCook();
                    Invalidate(); return;
                }
                tip = "把番茄块倒进锅里";
                Invalidate(); return;
            }
        };

        ContextMenuStrip cm = new ContextMenuStrip();
        cm.Font = new Font("Microsoft YaHei UI", 9.5f);
        ToolStripMenuItem reset = new ToolStripMenuItem("重新来一遍");
        reset.Click += (s, e) =>
        {
            hand = ""; eggCracked = false; boardTomato = false; boardChopped = false;
            panEgg = false; panTomato = false; cooking = false; dishDone = false; chopCount = 0;
            potScraped = false; bowlHasDish = false;
            tip = "锅和菜板都收拾干净了";
            Invalidate();
        };
        cm.Items.Add(reset);
        ContextMenuStrip = cm;
    }

    void StartCook()
    {
        if (cooking) return;
        cooking = true;
        cookStart = Environment.TickCount;
        tip = "开炒了……咕嘟咕嘟";
        Invalidate();
    }

    // ---- farm.txt 里的数字 ----
    bool HasKey(string key)
    {
        try
        {
            string f = Path.Combine(dir, "farm.txt");
            if (!File.Exists(f)) return false;
            string[] ls = File.ReadAllLines(f);
            for (int i = 0; i < ls.Length; i++)
            {
                string s = ls[i].Trim();
                int eq = s.IndexOf('=');
                if (eq > 0 && s.Substring(0, eq).Trim().ToLower() == key) return true;
            }
        }
        catch { }
        return false;
    }

    int ReadFarm(string key)
    {
        try
        {
            string f = Path.Combine(dir, "farm.txt");
            if (!File.Exists(f)) return 0;
            string[] ls = File.ReadAllLines(f);
            for (int i = 0; i < ls.Length; i++)
            {
                string s = ls[i].Trim();
                int eq = s.IndexOf('=');
                if (eq > 0 && s.Substring(0, eq).Trim().ToLower() == key)
                {
                    int v;
                    if (int.TryParse(s.Substring(eq + 1).Trim(), out v)) return v;
                }
            }
        }
        catch { }
        return 0;
    }

    void SetFarm(string key, int v)
    {
        try
        {
            string f = Path.Combine(dir, "farm.txt");
            int tomato = ReadFarm("tomato");
            int egg = ReadFarm("egg");
            if (key == "tomato") tomato = v; else egg = v;
            File.WriteAllText(f, "tomato=" + tomato + Environment.NewLine + "egg=" + egg + Environment.NewLine);
        }
        catch { }
    }

    string ReadCfg(string key)
    {
        try
        {
            string f = Path.Combine(dir, "config.ini");
            if (!File.Exists(f)) return "";
            string[] rows = File.ReadAllLines(f);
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

    void WriteCfg(string key, string val)
    {
        try
        {
            string f = Path.Combine(dir, "config.ini");
            string[] rows = File.Exists(f) ? File.ReadAllLines(f) : new string[0];
            List<string> outp = new List<string>();
            bool done = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i];
                int eq = s.IndexOf('=');
                if (eq <= 0 || s.Trim().StartsWith("#") || s.Trim().StartsWith(";")) { outp.Add(s); continue; }
                if (s.Substring(0, eq).Trim().ToLower() == key) { outp.Add(key + "=" + val); done = true; }
                else outp.Add(s);
            }
            if (!done) outp.Add(key + "=" + val);
            File.WriteAllLines(f, outp.ToArray());
        }
        catch { }
    }

    // ---- 画 ----
    void DrawEgg(Graphics g, int cx, int cy, bool cracked)
    {
        using (SolidBrush shell = new SolidBrush(Color.FromArgb(252, 246, 232)))
        using (Pen ln = new Pen(Color.FromArgb(206, 192, 168), 1.4f))
        {
            g.FillEllipse(shell, cx - 11, cy - 14, 22, 28);
            g.DrawEllipse(ln, cx - 11, cy - 14, 22, 28);
        }
        if (cracked)
        {
            using (Pen cr = new Pen(Color.FromArgb(150, 128, 100), 1.4f))
            {
                g.DrawLine(cr, cx - 6, cy - 2, cx - 1, cy + 3);
                g.DrawLine(cr, cx - 1, cy + 3, cx + 3, cy - 3);
                g.DrawLine(cr, cx + 3, cy - 3, cx + 7, cy + 2);
            }
        }
    }

    void DrawTomato(Graphics g, int cx, int cy, int r)
    {
        using (SolidBrush tb = new SolidBrush(Color.FromArgb(226, 76, 62)))
            g.FillEllipse(tb, cx - r, cy - r, r * 2, r * 2);
        using (SolidBrush hi = new SolidBrush(Color.FromArgb(110, 255, 226, 210)))
            g.FillEllipse(hi, cx - r + 3, cy - r + 3, (int)(r * 0.7f), (int)(r * 0.45f));
        using (SolidBrush cal = new SolidBrush(Color.FromArgb(80, 140, 66)))
            g.FillEllipse(cal, cx - 5, cy - r - 3, 10, 6);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        int w = ClientSize.Width, h = ClientSize.Height;

        // 墙 + 台面
        using (SolidBrush wall = new SolidBrush(Color.FromArgb(243, 233, 216)))
            g.FillRectangle(wall, 0, 0, w, 236);
        using (Pen tile = new Pen(Color.FromArgb(228, 216, 198), 1f))
        {
            for (int x = 0; x < w; x += 46) g.DrawLine(tile, x, 0, x, 236);
            for (int y = 0; y < 236; y += 40) g.DrawLine(tile, 0, y, w, y);
        }
        using (SolidBrush top = new SolidBrush(Color.FromArgb(176, 132, 92)))
            g.FillRectangle(top, 0, 236, w, h - 236);
        using (Pen edge = new Pen(Color.FromArgb(150, 110, 74), 2f))
            g.DrawLine(edge, 0, 236, w, 236);

        // 番茄篮
        using (SolidBrush bk = new SolidBrush(Color.FromArgb(214, 176, 116)))
        using (Pen bk2 = new Pen(Color.FromArgb(168, 132, 80), 2f))
        {
            g.FillRectangle(bk, basketRect);
            g.DrawRectangle(bk2, basketRect);
        }
        int tomatoN = ReadFarm("tomato");
        for (int i = 0; i < tomatoN && i < 6; i++)
            DrawTomato(g, basketRect.X + 24 + (i % 3) * 42, basketRect.Y + 34 + (i / 3) * 34, 14);
        using (SolidBrush tf = new SolidBrush(Color.FromArgb(70, 44, 24)))
            g.DrawString("番茄篮 " + tomatoN + " 个", fNum, tf, (float)(basketRect.X + 8), (float)(basketRect.Bottom - 26));

        // 菜板
        using (SolidBrush wood = new SolidBrush(Color.FromArgb(222, 190, 140)))
        using (Pen wl = new Pen(Color.FromArgb(184, 152, 106), 2f))
        {
            g.FillRectangle(wood, boardRect);
            g.DrawRectangle(wl, boardRect);
            g.DrawLine(wl, boardRect.X + 10, boardRect.Y + 10, boardRect.X + 10, boardRect.Bottom - 10);
        }
        if (boardTomato && !boardChopped) DrawTomato(g, boardRect.X + 86, boardRect.Y + 60, 26);
        if (boardChopped)
        {
            using (SolidBrush cut = new SolidBrush(Color.FromArgb(214, 66, 52)))
            {
                for (int i = 0; i < 4; i++)
                    g.FillRectangle(cut, boardRect.X + 26 + (i % 2) * 54, boardRect.Y + 34 + (i / 2) * 40, 42, 30);
            }
        }
        using (SolidBrush lab = new SolidBrush(Color.FromArgb(120, 96, 70)))
            g.DrawString("菜板", fTip, lab, (float)(boardRect.X + 8), (float)(boardRect.Y + 4));

        // 锅
        using (SolidBrush pn = new SolidBrush(Color.FromArgb(64, 64, 68)))
            g.FillEllipse(pn, panRect);
        using (SolidBrush inner = new SolidBrush(Color.FromArgb(46, 46, 50)))
            g.FillEllipse(inner, panRect.X + 12, panRect.Y + 12, panRect.Width - 24, panRect.Height - 24);
        if (panEgg)
        {
            using (SolidBrush yk = new SolidBrush(Color.FromArgb(252, 224, 136)))
                g.FillEllipse(yk, panRect.X + 40, panRect.Y + 38, panRect.Width - 80, panRect.Height - 76);
        }
        if (panTomato)
        {
            using (SolidBrush rd = new SolidBrush(Color.FromArgb(214, 66, 52)))
            {
                for (int i = 0; i < 4; i++)
                    g.FillEllipse(rd, panRect.X + 54 + (i % 2) * 44, panRect.Y + 46 + (i / 2) * 32, 26, 22);
            }
        }
        if (cooking)
        {
            double ph = Environment.TickCount / 1000.0 * 2.0;
            for (int i = 0; i < 3; i++)
            {
                int sx = panRect.X + 70 + i * 26 + (int)(Math.Sin(ph + i) * 6);
                int sy = panRect.Y - 22 - (int)(Math.Abs(Math.Sin(ph + i * 1.7)) * 26);
                using (SolidBrush sm = new SolidBrush(Color.FromArgb(70 - i * 18, 255, 255, 255)))
                    g.FillEllipse(sm, sx, sy, 16 - i * 2, 14 - i * 2);
            }
        }
        if (dishDone && !potScraped)
        {
            using (SolidBrush done = new SolidBrush(Color.FromArgb(246, 196, 120)))
                g.FillEllipse(done, panRect.X + 30, panRect.Y + 30, panRect.Width - 60, panRect.Height - 60);
            using (SolidBrush red = new SolidBrush(Color.FromArgb(214, 66, 52)))
            {
                for (int i = 0; i < 5; i++)
                    g.FillEllipse(red, panRect.X + 52 + (i % 3) * 38, panRect.Y + 44 + (i / 3) * 30, 22, 18);
            }
        }
        // 炒好后，菜板上摆一只碗
        if (dishDone)
        {
            int bx = bowlRect.X, by = bowlRect.Y, bw = bowlRect.Width, bh = bowlRect.Height;
            using (SolidBrush wb = new SolidBrush(Color.FromArgb(252, 252, 250)))
            using (Pen we = new Pen(Color.FromArgb(190, 190, 196), 2f))
            {
                g.FillEllipse(wb, bx, by + 12, bw, bh - 20);
                g.DrawEllipse(we, bx, by + 12, bw, bh - 20);
            }
            if (bowlHasDish || potScraped)
            {
                using (SolidBrush fd = new SolidBrush(Color.FromArgb(246, 196, 120)))
                    g.FillEllipse(fd, bx + 8, by + 22, bw - 16, bh - 36);
                using (SolidBrush rd = new SolidBrush(Color.FromArgb(214, 66, 52)))
                    for (int i = 0; i < 4; i++)
                        g.FillEllipse(rd, bx + 18 + (i % 2) * 22, by + 32 + (i / 2) * 13, 14, 11);
            }
            using (SolidBrush bl = new SolidBrush(Color.FromArgb(150, 120, 90)))
                g.DrawString(bowlHasDish ? "一碗菜" : "空碗", fTip, bl, (float)bx, (float)(by - 14));
        }
        using (SolidBrush lab2 = new SolidBrush(Color.FromArgb(230, 226, 220)))
            g.DrawString("锅", fTip, lab2, (float)(panRect.X + 12), (float)(panRect.Y + 6));

        // 蛋桶
        using (SolidBrush bkt = new SolidBrush(Color.FromArgb(206, 164, 108)))
        using (Pen bl = new Pen(Color.FromArgb(160, 124, 78), 2f))
        {
            g.FillRectangle(bkt, bucketRect);
            g.DrawRectangle(bl, bucketRect);
            g.DrawLine(bl, bucketRect.X, bucketRect.Y + 30, bucketRect.Right, bucketRect.Y + 30);
            g.DrawLine(bl, bucketRect.X, bucketRect.Bottom - 30, bucketRect.Right, bucketRect.Bottom - 30);
        }
        int eggN = ReadFarm("egg");
        for (int i = 0; i < eggN && i < 4; i++)
            DrawEgg(g, bucketRect.X + 32 + i * 34, bucketRect.Y + 60, false);
        using (SolidBrush ef = new SolidBrush(Color.FromArgb(70, 44, 24)))
            g.DrawString("鸡蛋桶 " + eggN + " 个", fNum, ef, (float)(bucketRect.X + 8), (float)(bucketRect.Bottom - 26));

        // 标题
        using (SolidBrush ttl = new SolidBrush(Color.FromArgb(86, 68, 50)))
            g.DrawString("大肥鱼的厨房", fTitle, ttl, 20f, 12f);

        // 提示条
        if (tip.Length > 0)
        {
            using (SolidBrush tb = new SolidBrush(Color.FromArgb(252, 250, 242)))
            using (Pen tp = new Pen(Color.FromArgb(214, 200, 178), 1.2f))
            using (SolidBrush tt = new SolidBrush(Color.FromArgb(74, 60, 46)))
            {
                SizeF sz = g.MeasureString(tip, fTip);
                Rectangle r = new Rectangle(20, 176, (int)(sz.Width + 24), (int)(sz.Height + 14));
                if (r.Width > w - 40) r.Width = w - 40;
                g.FillRectangle(tb, r);
                g.DrawRectangle(tp, r);
                g.DrawString(tip, fTip, tt, (float)(r.X + 12), (float)(r.Y + 7));
            }
        }

        // 手上拿着的东西，跟着鼠标走
        if (hand != "" && cursor.X > 0)
        {
            if (hand == "egg") DrawEgg(g, cursor.X, cursor.Y, eggCracked);
            else if (hand == "tomato") DrawTomato(g, cursor.X, cursor.Y, 16);
            else
            {
                using (SolidBrush cut = new SolidBrush(Color.FromArgb(214, 66, 52)))
                    g.FillRectangle(cut, cursor.X - 18, cursor.Y - 12, 36, 24);
            }
        }
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        try { tickFull.Stop(); } catch { }
        try { fTitle.Dispose(); fTip.Dispose(); fNum.Dispose(); } catch { }
        base.OnFormClosed(e);
    }
}


// 福利管理区：看状态、把今天之后的天数存起来、把存着的取出来用
class WelfareForm : Form
{
    PetForm pet;
    Label info;

    public WelfareForm(PetForm p)
    {
        pet = p;
        Text = "福利管理区";
        ClientSize = new Size(560, 480);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(248, 250, 252);
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = false;
        Font = new Font("Microsoft YaHei UI", 10f);

        Label head = new Label();
        head.Text = "福利管理区";
        head.Font = new Font("Microsoft YaHei UI", 15f, FontStyle.Bold);
        head.ForeColor = Color.FromArgb(40, 70, 110);
        head.SetBounds(24, 16, 320, 34);
        Controls.Add(head);

        info = new Label();
        info.Font = new Font("Microsoft YaHei UI", 10.5f);
        info.ForeColor = Color.FromArgb(60, 60, 70);
        info.SetBounds(24, 60, 512, 170);
        Controls.Add(info);

        // ---- 会员卡 · 试用：填数字 + 选秒/分/时 ----
        Label tCap = new Label();
        tCap.Text = "会员卡 · 试用时长";
        tCap.Font = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);
        tCap.ForeColor = Color.FromArgb(40, 70, 110);
        tCap.SetBounds(24, 232, 200, 24);
        Controls.Add(tCap);

        TextBox tNum = new TextBox();
        tNum.Font = new Font("Microsoft YaHei UI", 11f);
        tNum.Text = "5";
        tNum.TextAlign = HorizontalAlignment.Center;
        tNum.SetBounds(24, 260, 90, 30);
        tNum.MaxLength = 6;
        Controls.Add(tNum);

        ComboBox tUnit = new ComboBox();
        tUnit.Font = new Font("Microsoft YaHei UI", 11f);
        tUnit.DropDownStyle = ComboBoxStyle.DropDownList;
        tUnit.Items.Add("秒");
        tUnit.Items.Add("分");
        tUnit.Items.Add("时");
        tUnit.SelectedIndex = 1;
        tUnit.SetBounds(122, 260, 76, 30);
        Controls.Add(tUnit);

        Button tGo = new Button();
        tGo.Text = "开始试用";
        tGo.SetBounds(208, 258, 130, 34);
        tGo.Click += delegate
        {
            int v = 0;
            if (!int.TryParse(tNum.Text.Trim(), out v)) { pet.StartTrial(0, "分"); return; }
            string unit = tUnit.SelectedItem == null ? "分" : tUnit.SelectedItem.ToString();
            pet.StartTrial(v, unit);
            Refresh2();
        };
        Controls.Add(tGo);

        Label tHint = new Label();
        tHint.Font = new Font("Microsoft YaHei UI", 9f);
        tHint.ForeColor = Color.FromArgb(120, 120, 130);
        tHint.SetBounds(348, 264, 190, 24);
        tHint.Text = "最多 1 小时，只能用一次";
        Controls.Add(tHint);

        Button b3 = new Button();
        b3.Text = "关闭";
        b3.SetBounds(428, 302, 108, 42);
        b3.Click += delegate { Close(); };
        Controls.Add(b3);

        Label tip = new Label();
        tip.Font = new Font("Microsoft YaHei UI", 9f);
        tip.ForeColor = Color.FromArgb(120, 120, 130);
        tip.SetBounds(24, 352, 512, 86);
        tip.Text = "「试用」：填个数字，后面选秒、分、时，最多 1 小时，一台电脑只能用一次。\r\n"
                 + "用完就断，不会自动续，也不会扣你自己的东西。";
        Controls.Add(tip);

        Refresh2();
    }

    void Refresh2()
    {
        info.Text = "【会员卡 · 试用】" + pet.MemberStatusText();
    }
}

// ==================== 餐桌：摆菜 → 摇铃 → 给勺子 → 吃饭 ====================
class TableForm : Form
{
    string dir;
    PetForm pet;
    bool served = false;    // 菜已经摆到桌上
    bool called = false;    // 摇过铃，她过来了
    bool eaten = false;
    bool spoonHinted = false;
    bool rice = false;      // 桌上还有一碗白饭（从电饭煲那边拖过来的）
    string tip = "右键大肥鱼「去餐桌」进来；厨房炒好的菜会端到这儿";
    Font fTitle, fTip, fNum;

    Rectangle bowlRect = new Rectangle(214, 262, 104, 82);
    Rectangle riceRect = new Rectangle(352, 262, 104, 82);
    Rectangle bellRect = new Rectangle(516, 108, 66, 66);

    // 白饭被拖到餐桌窗口上了
    public void OnRiceServed()
    {
        rice = true;
        tip = "白饭也上桌了，点一下桌子摆好，再摇铃叫她";
        Invalidate();
    }

    public TableForm(string d, PetForm p)
    {
        dir = d; pet = p;
        Text = "餐桌";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false; MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(640, 420);
        DoubleBuffered = true;
        BackColor = Color.FromArgb(246, 238, 226);

        fTitle = new Font("Microsoft YaHei UI", 12f, FontStyle.Bold);
        fTip = new Font("Microsoft YaHei UI", 9f);
        fNum = new Font("Microsoft YaHei UI", 10f, FontStyle.Bold);

        if (ReadCfg("table_served") == "1") served = true;
        if (ReadCfg("table_rice") == "1") rice = true;
        if (served) tip = "菜已经摆好了，点右上角的铃铛叫她";
        else if (ReadCfg("table_dish").Length > 0 || rice) tip = "菜在桌边，点一下桌子摆上来";

        MouseDown += (s, e) =>
        {
            if (e.Button != MouseButtons.Left) return;
            Point q = e.Location;
            string dn = ReadCfg("table_dish");

            if (bellRect.Contains(q))
            {
                if (dn.Length == 0 && !rice) { tip = "桌上还是空的，摇铃她也不会来"; Invalidate(); return; }
                if (!served) { served = true; WriteCfg("table_served", "1"); }
                if (called) { tip = "她已经到了，别摇了"; Invalidate(); return; }
                called = true;
                pet.ComeToTable(this);
                tip = "铃响了，她过来了";
                Invalidate(); return;
            }

            if (bowlRect.Contains(q) || riceRect.Contains(q))
            {
                if (eaten) { tip = "已经吃完了，碗也空了"; Invalidate(); return; }
                if (dn.Length == 0 && !rice) { tip = "碗是空的，去厨房炒个菜端过来"; Invalidate(); return; }
                if (!served)
                {
                    served = true;
                    WriteCfg("table_served", "1");
                }
                if (!called)
                {
                    called = true;
                    pet.ComeToTable(this);
                    tip = "先得叫她过来——铃响了，她正在走过来";
                    Invalidate(); return;
                }
                if (!pet.HasSpoon())
                {
                    pet.SayNoSpoon();
                    tip = "（她端着碗，一脸茫然地看着你）右键大肥鱼 → 给她一把勺子";
                    if (!spoonHinted)
                    {
                        spoonHinted = true;
                        MessageBox.Show("她手里没有勺子，吃不了。\n\n右键大肥鱼 → 「给她一把勺子」，再回来点这只碗。", "还差一把勺子");
                    }
                    Invalidate(); return;
                }
                eaten = true;
                served = false;
                WriteCfg("table_dish", "");
                WriteCfg("table_served", "0");
                WriteCfg("table_rice", "0");
                pet.EatAtTable(dn, rice);
                rice = false;
                tip = "吃完了，碗也空了";
                Invalidate(); return;
            }

            // 点桌子：把菜摆上桌
            if (dn.Length == 0 && !rice) { tip = "桌上什么也没有，去厨房炒个菜端过来"; Invalidate(); return; }
            if (!served)
            {
                served = true;
                WriteCfg("table_served", "1");
                string onTable = dn.Length > 0 ? ("「" + dn + "」") : "白饭";
                if (dn.Length > 0 && rice) onTable += "和一碗白饭";
                tip = onTable + "摆上桌了，点右上角铃铛叫她";
                Invalidate(); return;
            }
            tip = "菜已经摆好了，点铃铛";
            Invalidate();
        };
    }

    string ReadCfg(string key)
    {
        try
        {
            string f = Path.Combine(dir, "config.ini");
            if (!File.Exists(f)) return "";
            string[] rows = File.ReadAllLines(f);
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

    void WriteCfg(string key, string val)
    {
        try
        {
            string f = Path.Combine(dir, "config.ini");
            string[] rows = File.Exists(f) ? File.ReadAllLines(f) : new string[0];
            List<string> outp = new List<string>();
            bool done = false;
            for (int i = 0; i < rows.Length; i++)
            {
                string s = rows[i];
                int eq = s.IndexOf('=');
                if (eq <= 0 || s.Trim().StartsWith("#") || s.Trim().StartsWith(";")) { outp.Add(s); continue; }
                if (s.Substring(0, eq).Trim().ToLower() == key) { outp.Add(key + "=" + val); done = true; }
                else outp.Add(s);
            }
            if (!done) outp.Add(key + "=" + val);
            File.WriteAllLines(f, outp.ToArray());
        }
        catch { }
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        Graphics g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        int w = ClientSize.Width, h = ClientSize.Height;

        // 墙
        using (SolidBrush wall = new SolidBrush(Color.FromArgb(250, 246, 238)))
            g.FillRectangle(wall, 0, 0, w, 210);
        // 桌面
        using (SolidBrush top = new SolidBrush(Color.FromArgb(178, 134, 94)))
            g.FillRectangle(top, 0, 210, w, h - 210);
        using (Pen edge = new Pen(Color.FromArgb(150, 110, 74), 2f))
            g.DrawLine(edge, 0, 210, w, 210);
        // 桌布
        using (SolidBrush cloth = new SolidBrush(Color.FromArgb(238, 232, 220)))
            g.FillRectangle(cloth, 96, 232, 440, 150);

        // 碗
        string dn = ReadCfg("table_dish");
        bool showDish = served && dn.Length > 0;
        bool showRice = served && rice;

        using (SolidBrush wb = new SolidBrush(Color.FromArgb(253, 253, 251)))
        using (Pen we = new Pen(Color.FromArgb(190, 190, 196), 2f))
        {
            g.FillEllipse(wb, bowlRect.X, bowlRect.Y + 14, bowlRect.Width, bowlRect.Height - 24);
            g.DrawEllipse(we, bowlRect.X, bowlRect.Y + 14, bowlRect.Width, bowlRect.Height - 24);
            if (showDish && showRice)   // 菜和白饭同时在桌上，摆两只碗
            {
                g.FillEllipse(wb, riceRect.X, riceRect.Y + 14, riceRect.Width, riceRect.Height - 24);
                g.DrawEllipse(we, riceRect.X, riceRect.Y + 14, riceRect.Width, riceRect.Height - 24);
            }
        }
        if (showDish)
        {
            using (SolidBrush fd = new SolidBrush(Color.FromArgb(246, 176, 108)))
                g.FillEllipse(fd, bowlRect.X + 12, bowlRect.Y + 26, bowlRect.Width - 24, bowlRect.Height - 46);
            using (SolidBrush rd = new SolidBrush(Color.FromArgb(214, 66, 52)))
                for (int i = 0; i < 5; i++)
                    g.FillEllipse(rd, bowlRect.X + 26 + (i % 3) * 24, bowlRect.Y + 38 + (i / 3) * 16, 18, 14);
            using (SolidBrush sf = new SolidBrush(Color.FromArgb(60, 50, 40)))
                g.DrawString(dn, fTip, sf, (float)(bowlRect.X - 6), (float)(bowlRect.Bottom + 4));
        }
        if (showRice)
        {
            Rectangle rr = showDish ? riceRect : bowlRect;
            using (SolidBrush rb = new SolidBrush(Color.FromArgb(255, 246, 219)))
                g.FillEllipse(rb, rr.X + 12, rr.Y + 26, rr.Width - 24, rr.Height - 46);
            using (SolidBrush gr = new SolidBrush(Color.FromArgb(232, 222, 196)))
                for (int i = 0; i < 14; i++)
                    g.FillEllipse(gr, rr.X + 20 + (i % 7) * 11, rr.Y + 34 + (i / 7) * 12, 5, 4);
            using (SolidBrush sf2 = new SolidBrush(Color.FromArgb(60, 50, 40)))
                g.DrawString("白饭", fTip, sf2, (float)(rr.X + 8), (float)(rr.Bottom + 4));
        }

        // 铃铛
        using (SolidBrush b1 = new SolidBrush(Color.FromArgb(232, 184, 88)))
        {
            g.FillEllipse(b1, bellRect);
            g.FillRectangle(b1, bellRect.X - 8, bellRect.Y + 46, bellRect.Width + 16, 12);
        }
        using (SolidBrush b2 = new SolidBrush(Color.FromArgb(120, 92, 44)))
            g.FillEllipse(b2, bellRect.X + 26, bellRect.Y + 62, 14, 12);
        using (SolidBrush bl = new SolidBrush(Color.FromArgb(120, 96, 70)))
            g.DrawString(called ? "已叫过" : "摇铃叫她", fTip, bl, (float)bellRect.X - 6, (float)bellRect.Y - 20);

        // 标题
        using (SolidBrush ttl = new SolidBrush(Color.FromArgb(86, 68, 50)))
            g.DrawString("餐桌", fTitle, ttl, 20f, 14f);

        // 提示条
        using (SolidBrush tb = new SolidBrush(Color.FromArgb(252, 250, 242)))
        using (Pen tp = new Pen(Color.FromArgb(214, 200, 178), 1.2f))
        using (SolidBrush tt = new SolidBrush(Color.FromArgb(74, 60, 46)))
        {
            SizeF sz = g.MeasureString(tip, fTip);
            Rectangle r = new Rectangle(20, 46, (int)(sz.Width + 24), (int)(sz.Height + 14));
            if (r.Width > w - 40) r.Width = w - 40;
            g.FillRectangle(tb, r);
            g.DrawRectangle(tp, r);
            g.DrawString(tip, fTip, tt, (float)(r.X + 12), (float)(r.Y + 7));
        }
    }
}
