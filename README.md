# 大肥鱼桌宠 🐋

一只会聊天、会卖萌的 Windows 桌面宠物。基于 C# WinForms 开发，轻量、无 Electron 依赖，双击即用。

> 作者：抖音 **123MC**（抖音号 `TT.MoCan.`）

---

## ✨ 功能

- 🖥️ **桌面常驻**：透明无边框窗口，置顶显示，可拖动
- 💬 **AI 对话**：接入 OpenAI 兼容接口（默认智谱 GLM-4-Flash，免费）
- 🎬 **动画系统**：待机 / 睡觉 / 互动等多套逐帧动画
- 🍚 **养成系统**：好感度、喂食、投喂记录本地保存
- 🧠 **记忆系统**：对话记忆持久化，重启不丢
- ⌨️ **快捷键交互**：右键菜单、双击互动

---

## 📁 目录结构

```
damafeiyu-pet/
├── assets/               # 动画帧、图标资源（127 个文件）
├── src/
│   ├── Pet.cs            # 主程序：窗口、动画、交互
│   ├── ChatForms.cs      # 对话窗口与 AI 接口调用
│   └── ...
├── 大肥鱼.exe             # 编译好的成品，双击运行
├── 启动大肥鱼.bat         # 启动脚本
├── 重新编译.bat           # 一键重新编译
├── 填Key页面.hta          # 图形化配置 API Key
├── config.example.ini    # 配置模板（复制为 config.ini 后填写）
└── .gitignore
```

---

## 🚀 使用

### 直接运行

双击 `大肥鱼.exe` 即可。

### 配置 AI 对话

1. 把 `config.example.ini` 复制一份，改名为 `config.ini`
2. 打开 <https://bigmodel.cn> 注册（手机号即可）
3. 控制台 → API Key → 新建 → 复制
4. 粘贴到 `config.ini` 的 `api_key=` 后面
5. 或者直接双击 `填Key页面.hta`，图形化填

> 默认模型 `glm-4-flash` 完全免费，输入输出都不收费。
> 想换别家：改 `base_url` 和 `model`，任何 OpenAI 兼容接口都能用。

### 重新编译

双击 `重新编译.bat`（需要 .NET Framework 自带的 `csc.exe`，Windows 10/11 无需额外安装）。

---

## ⚠️ 注意

- `config.ini` 含你的 API Key，**已被 .gitignore 排除**，不会上传
- `affection.txt` / `farm.txt` / `memory.txt` / `memory/` 是本地运行数据，也不上传
- 大肥鱼.exe 是 Windows 程序，安卓版另行发布

---

## 📄 许可

仅供学习交流使用。