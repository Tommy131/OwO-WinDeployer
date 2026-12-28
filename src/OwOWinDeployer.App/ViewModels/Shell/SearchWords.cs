namespace OwOWinDeployer.App.ViewModels.Shell;

/// <summary>Other words people look for a page or a program by: above all what they want to do, in all three languages.</summary>
internal static class SearchWords
{
    internal static string Page(string? pageKey) => pageKey switch
    {
        "nav.devices" => "配对 设备 无界鼠标 传文件 两台电脑 共享键盘 共享鼠标 手机 pair pairing device PC PowerToys Mouse Without Borders send files share keyboard mouse koppeln Geräte Maus ohne Grenzen Dateien senden Tastatur teilen",
        "nav.clip" => "剪贴板 同步 复制粘贴 跨电脑复制 clipboard sync copy paste Zwischenablage synchronisieren kopieren einfügen",
        "nav.installCenter" => "安装 卸载 软件 应用 商店 浏览器 装软件 装机 更新软件 install uninstall apps software update installieren deinstallieren Programme Software entfernen",
        "nav.gnomeRemoteDesktop" => "远程桌面 远程连接 控制另一台电脑 rdp vnc mstsc ubuntu gnome windows linux xrdp kde macos remote desktop control Remotedesktop Fernzugriff fernsteuern",
        "nav.startup" => "开机启动 自启动 启动项 开机慢 开机加速 startup autostart boot slow start Autostart Systemstart hochfahren Windows-Start",
        "nav.diskClean" => "清理 垃圾 缓存 空间 C盘满了 磁盘满 腾空间 cleanup clean cache disk space full free up aufräumen löschen Speicherplatz Festplatte voll Müll Zwischenspeicher",
        "nav.processes" => "进程 任务管理器 结束进程 卡死 没响应 关掉程序 process task manager kill frozen not responding Prozess Aufgabenmanager Task-Manager beenden abschießen hängt",
        "nav.settings" => "设置 选项 主题 夜间模式 语言 外观 换语言 settings theme dark mode language Einstellungen Optionen Sprache Design Darstellung Dunkelmodus",
        "nav.systemOverview" => "系统 概览 硬件 温度 功耗 硬盘 内存 显卡 看配置 电脑配置 system hardware overview temp specs graphics Rechner Übersicht Hardware Temperatur Arbeitsspeicher Festplatte Verbrauch Grafikkarte",
        "nav.envVars" => "环境变量 path env variables Umgebungsvariable Pfad",
        "nav.maintenance" => "系统维护 修复 sfc dism 蓝屏 事件 日志 修电脑 上不了网 更新失败 图标不对 maintenance repair fix no internet update fails Wartung reparieren Bluescreen Absturz Fehler Ereignisse kein Internet",
        "nav.power" => "省电 高性能 电源计划 续航 耗电 power plan battery performance Energiesparplan Akku Leistung Strom sparen",
        "nav.tweaks" => "扩展名 隐藏文件 右键菜单 任务栏 优化 file extensions hidden files taskbar context menu Dateiendungen versteckte Dateien Taskleiste",
        "nav.hosts" => "hosts 域名 屏蔽 映射 屏蔽网站 block website Domain sperren blockieren Zuordnung",
        "nav.backup" => "备份 还原 导出 配置 换电脑 换新电脑 搬家 迁移 sync backup restore move to a new PC Sicherung sichern wiederherstellen exportieren Konfiguration neuer PC umziehen",
        "nav.ftp" => "传文件 文件传输 共享文件夹 上传 下载 ftp sftp transfer files share folder upload Dateien übertragen Ordner freigeben hochladen",
        "nav.fleet" => "批量 多台电脑 机房 many computers at once several PCs mehrere PCs Flotte",
        "nav.sshTools" => "ssh 密钥 远程安装 key remote install Schlüssel Ferninstallation",
        "nav.terminal" => "命令行 控制台 cmd powershell bash ssh command line console Befehlszeile Eingabeaufforderung Konsole",
        "nav.wsl" => "linux ubuntu debian 子系统 subsystem",
        "nav.serviceConfig" => "nginx apache tomcat php 建站 网站服务 web server website Webserver Webseite",
        "nav.networkTools" => "网速 测网速 网络测试 延迟 丢包 端口 ping network test latency port scan Netzwerk testen Latenz",
        "nav.cloudflare" => "域名 动态域名 公网 IP ddns dns domain dynamic Domain dynamische",
        "nav.stringTools" => "生成密码 哈希 编码 md5 base64 json uuid password generator hash encode Passwort erzeugen kodieren",
        "nav.quota" => "用量 余额 剩余额度 claude codex usage balance limit Verbrauch Guthaben Kontingent",
        "nav.typingTest" => "打字 练打字 打字速度 typing speed test Tippen Tippgeschwindigkeit",
        "nav.launcher" => "快捷方式 常用 打开网站 shortcuts favourites open Verknüpfungen Favoriten öffnen",
        "nav.pets" => "桌宠 宠物 喂食 日记 打字 pet feed diary Haustier Maskottchen füttern Tagebuch Tippen",
        _ => "",
    };

    internal static string App(string category, string id)
    {
        var kind = category.ToLowerInvariant() switch
        {
            "office" => "办公软件 office 文档 表格 Büro Dokumente Tabellen Textverarbeitung",
            "browser" => "浏览器 上网 browser web Internet surfen Webbrowser",
            "media" => "影音 视频 音乐 播放器 media player video audio Musik Film Wiedergabe Abspielen",
            "games" => "游戏 娱乐 game Spiele Unterhaltung",
            "tools" => "工具 实用 tools utility Werkzeuge Hilfsprogramme",
            "dev" => "开发 编程 dev code Entwicklung Programmieren",
            _ => "",
        };
        return kind + " " + Purpose(id);
    }

    private static readonly (string[] Ids, string Words)[] Purposes =
    [
        (["jianying", "capcut", "shotcut", "kdenlive"], "剪视频 视频剪辑 编辑视频 做视频 edit video editing cut Video schneiden Videoschnitt bearbeiten"),
        (["obs", "sharex", "screentogif", "bilibili-livehime"], "录屏 录制屏幕 直播 record screen recording stream Bildschirm aufnehmen Bildschirmaufnahme"),
        (["snipaste", "flameshot", "sharex", "pixpin", "greenshot"], "截图 截屏 screenshot capture Bildschirmfoto"),
        (["gimp", "krita", "paint-net", "inkscape", "darktable", "figma"], "修图 图片编辑 画图 改图片 P图 edit photo picture draw Foto Bild bearbeiten zeichnen"),
        (["vlc", "potplayer", "mpv", "mpc-hc", "k-lite"], "看视频 看电影 播放视频 watch movies play video Filme ansehen"),
        (["netease-music", "qq-music", "spotify", "foobar2000", "aimp", "itunes"], "听歌 听音乐 listen music Musik hören"),
        (["audacity"], "录音 剪音频 剪歌 record edit audio Ton aufnehmen Audio schneiden"),
        (["handbrake", "ffmpeg"], "转格式 视频转换 压缩视频 convert compress video umwandeln"),
        (["irfanview", "imageglass", "xnviewmp"], "看图 看图片 view pictures photos Bilder ansehen"),
        (["7zip", "bandizip", "winrar", "nanazip", "peazip"], "压缩 解压 压缩包 zip rar archive unpack extract entpacken packen Archiv"),
        (["todesk", "anydesk", "teamviewer", "rustdesk", "ultraviewer"], "远程控制 远程协助 控制另一台电脑 remote control support Fernsteuerung Fernwartung"),
        (["localsend", "syncthing"], "传文件 发文件 同步文件 send transfer sync files Dateien senden übertragen"),
        (["baidu-netdisk", "aliyundrive", "quark-cloud", "google-drive", "dropbox"], "网盘 云盘 cloud storage drive Cloud-Speicher"),
        (["thunder", "motrix", "qbittorrent", "yt-dlp"], "下载工具 下载文件 download manager torrent herunterladen Downloads"),
        (["wechat", "qq", "tim", "telegram", "discord", "slack", "teams", "whatsapp", "signal", "wecom", "feishu", "dingtalk"], "聊天 社交 通讯 发消息 chat messaging Nachrichten Messenger"),
        (["tencent-meeting", "zoom", "teams", "feishu", "dingtalk"], "开会 视频会议 网课 video meeting call conference Videokonferenz Besprechung"),
        (["wps", "libreoffice", "microsoft-office", "onlyoffice", "tencent-docs"], "写文档 做表格 做PPT 幻灯片 word excel powerpoint spreadsheet slides Präsentation Tabelle"),
        (["acrobat-reader", "foxit-reader", "sumatra-pdf", "pdf-xchange-editor", "pdfsam"], "看PDF 打开PDF read open pdf lesen öffnen"),
        (["pdfsam", "pdf-xchange-editor"], "合并PDF 拆分PDF 改PDF merge split edit pdf zusammenfügen teilen"),
        (["notion", "obsidian", "joplin", "logseq", "siyuan", "youdao-note", "typora", "marktext"], "记笔记 笔记 notes writing Notizen"),
        (["thunderbird", "foxmail", "emclient"], "收邮件 发邮件 邮箱 email mail E-Mail"),
        (["bitwarden", "keepassxc", "1password"], "存密码 密码管理 password manager Passwörter verwalten"),
        (["deepl", "goldendict", "iciba", "youdao-translate", "copytranslator"], "翻译 查单词 词典 translate dictionary übersetzen Wörterbuch"),
        (["geek-uninstaller", "revo-uninstaller"], "卸载软件 卸不掉 uninstall leftovers deinstallieren"),
        (["everything", "listary"], "找文件 搜文件 find search files Dateien suchen finden"),
        (["wiztree", "windirstat", "spacesniffer"], "什么占空间 磁盘占用 C盘满了 what uses disk space Speicherplatz belegt"),
        (["recuva", "diskgenius"], "恢复文件 找回删除的文件 数据恢复 recover deleted files gelöschte Dateien wiederherstellen"),
        (["rufus", "etcher", "ventoy"], "启动盘 做U盘 装系统 bootable usb install windows Boot-Stick"),
        (["cinebench", "geekbench", "furmark", "crystaldiskmark", "occt"], "跑分 测试性能 烤机 benchmark stress test Leistung testen"),
        (["hwinfo", "hwmonitor", "aida64", "cpu-z", "gpu-z", "libre-hardware-monitor", "trafficmonitor"], "看温度 看配置 硬件信息 temperature specs Temperatur Hardware-Infos"),
        (["vmware", "virtualbox", "qemu", "multipass"], "虚拟机 装另一个系统 virtual machine virtuelle Maschine"),
        (["claude", "doubao", "yuanbao", "chatbox", "cherry-studio"], "AI 聊天 人工智能 问AI assistant KI-Assistent"),
        (["xmind"], "思维导图 脑图 mind map Mindmap"),
        (["anki"], "背单词 记忆卡 flash cards Karteikarten Vokabeln"),
        (["calibre"], "电子书 看书 ebooks E-Books"),
        (["zotero"], "论文 文献 papers references Literatur"),
        (["flux"], "护眼 蓝光 blue light eyes Blaulicht"),
    ];

    /// <summary>What a program is for, in the words of someone who does not know its name.</summary>
    internal static string Purpose(string id) => string.Join(' ', Purposes.Where(p => p.Ids.Contains(id, StringComparer.OrdinalIgnoreCase)).Select(p => p.Words));

    public static string Theme(string key) => key switch
    {
        "light" => "浅色 白天 亮色 light day hell Tag",
        "dark" => "深色 夜间模式 暗黑 dark night dunkel Nacht Dunkelmodus",
        _ => "跟随系统 自动 system auto automatisch wie Windows",
    };
}
