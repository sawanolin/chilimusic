<div align="center">
  <img src="https://raw.githubusercontent.com/sawanolin/chilimusic/v1.4.6/src/Resources/chilimusic.png" alt="" width="92">
  <h1>chilimusic</h1>
  <p><strong>把喜欢的音乐，铺成一桌唱片。</strong></p>
  <p>一款 Windows 桌面播放器，连接本地音乐、Navidrome 私人曲库和网易云音乐。</p>
  <p>
    <a href="https://github.com/sawanolin/chilimusic/releases/download/v1.4.6/chilimusic-1.4.6-setup-x64.exe"><img alt="下载 Windows x64 安装包" src="https://img.shields.io/badge/Windows_x64-%E4%B8%8B%E8%BD%BD_1.4.6-237A86?style=for-the-badge&amp;labelColor=172A40"></a>
  </p>
  <p>
    <a href="https://github.com/sawanolin/chilimusic/releases/download/v1.4.6/chilimusic-1.4.6-android.apk">下载 Android 伴侣</a>　·　
    <a href="https://github.com/sawanolin/chilimusic/releases/tag/v1.4.6">版本说明</a>　·　
    <a href="新版说明.md">使用指南</a>　·　
    <a href="#安装与更新">安装与更新</a>　·　
    <a href="https://github.com/sawanolin/chilimusic/issues">反馈问题</a>
  </p>
</div>

![唱片池全景，夏日入侵企画《想去海边》正在播放](docs/images/pool-table.webp)

## 从一张封面开始

在播放栏点 **唱片池**，当前队列就会铺满桌面。拖动浏览，滚轮缩放。点一张封面，唱片带着涟漪浮出水面。再点一下，或把它向下拖，唱片沉回原位，音乐继续。

<p align="center">
  <img width="49%" src="docs/images/pool-rise.webp" alt="点选《想去海边》，水纹从唱片边缘散开">
  <img width="49%" src="docs/images/pool.webp" alt="唱片浮起，背景虚化，下方显示歌名和歌词">
</p>

想细看浮沉过程，可以在 **•••** 里放慢、重演或手动调整深度。翻到远处时，点 **回到当前**，正在播放的那张唱片就会回到眼前。

## 三种曲库，同一个播放队列

| 音乐来源 | 从哪里开始 | 常用功能 |
| :-- | :-- | :-- |
| **本地音乐** | 拖入文件，或添加音乐目录 | 自动扫描、拼音搜索、CUE 分轨、标签与封面编辑 |
| **Navidrome** | 在设置里连接自己的服务器 | 浏览私人收藏、维护歌单、缓存到本机离线听 |
| **网易云音乐** | 切换来源，用官方手机 App 扫码登录 | 搜索歌曲与专辑、查看每日推荐、收藏与授权下载 |

![夏日入侵企画的歌手页，右侧为当前的播放队列](docs/images/main-product.webp)

简洁和详细列表都在序号旁显示专辑封面。双击歌曲开始播放，右键安排下一首。翻看其他专辑时，当前队列和进度会保留。网易云音乐的完整播放、音质和下载范围取决于曲目版权与账号权益。

## 看歌词，或让封面铺满屏幕

<p align="center">
  <img width="49%" src="docs/images/immersive-player.webp" alt="唱片歌词模式，黑胶与同步歌词">
  <img width="49%" src="docs/images/album-wall.webp" alt="深色专辑墙，封面下方同时显示当前句和下一句">
</p>

- **唱片歌词**　点击播放栏封面，展开黑胶和同步歌词。双击歌词跳到那一句，也可以匹配版本、查看翻译或微调时间。
- **专辑墙**　按 <kbd>Ctrl</kbd> + <kbd>Shift</kbd> + <kbd>P</kbd> 打开。左边上下翻阅封面，右边跟随当前唱片换色。左下角可调节音量或静音。按 <kbd>Esc</kbd> 回到曲库。
- **跟随封面**　在设置的「常规」页选择「跟随封面」，主题色随切歌平滑过渡。可单独调整背景渐变强度。
- **进度预览**　把鼠标移到进度条上，先看目标时间和对应歌词。可解码且不超过 20 分钟的本地文件和 Navidrome 离线曲目还会显示波形。

## 在沙发上，用手机翻唱片

在电脑上打开 **手机遥控**，手机连接同一可信局域网，扫码并输入配对码。可以直接用浏览器，也可以安装 [Android 伴侣](https://github.com/sawanolin/chilimusic/releases/download/v1.4.6/chilimusic-1.4.6-android.apk)（Android 8.0 及以上）。在 App 内扫码后，可通过通知栏、锁屏和桌面微件控制播放。

网页和 App 各配对一次即可。电脑播放器重启后会自动恢复已开启的遥控，重开 App 或用同一浏览器打开原地址即可连接。手动关闭遥控会保留配对，再次开启后可继续使用。在公用手机上使用后，请点「断开并解除配对」。

选择「手机播放」后，App 在手机上解码原始音频流，手机音量与电脑分开调节。播放页显示当前解码格式。电脑需要保持运行，账号和曲库仍由电脑管理。

<p align="center">
  <img width="24%" src="docs/images/phone-wall.webp" alt="手机遥控的纵向专辑墙">
  <img width="24%" src="docs/images/phone-table.webp" alt="手机上拖动唱片池">
  <img width="24%" src="docs/images/phone-pool.webp" alt="《New Boy》浮出水面">
  <img width="24%" src="docs/images/phone-player.webp" alt="房东的猫与陈婧霏《New Boy》的手机播放页">
</p>

在 **曲库 → 网易云音乐** 里搜索单曲、歌手、专辑和歌单，也可以从我喜欢、每日推荐和排行榜选歌。点爱心收藏，点「…」加入自己的歌单。逛曲库时，可在底部迷你播放栏暂停、切歌。

手指滑过专辑墙，电脑上的封面跟着滚动。进入唱片池，还能同步拖动、双指缩放和唱片浮沉。默认由电脑发声，也能切到手机继续听，电脑需保持运行。

**电脑前 · 沙发 · 耳机**　轻点播放栏里的听音位置，切换音箱低频校正或耳机均衡曲线。还可以按位置记住输出设备和播放界面。[了解测量与调音](新版说明.md#听音空间)

## 工作时，留一行就够了

桌面歌词上方有一个「拖动歌词」手柄，按住就能挪动位置。鼠标移入时可调字号和显示范围，锁定后只留下歌词。

<p align="center">
  <img src="docs/images/taskbar-playing.png" alt="任务栏控件，正在播放 New Boy" width="340">
</p>

任务栏上就能切歌，滚轮调音量。单击歌名或封面打开迷你播放器，双击回到主窗口。开关在 **设置 → 任务栏 → 启用任务栏播放器**。

<details>
<summary>查看迷你播放器与托盘菜单</summary>
<p align="center">
  <img width="51%" src="docs/images/mini-player.png" alt="迷你播放器与底部歌词">
  <img width="36%" src="docs/images/tray-menu.png" alt="系统托盘快捷菜单">
</p>
</details>

## 安装与更新

1. 下载 [chilimusic 1.4.6 安装包](https://github.com/sawanolin/chilimusic/releases/download/v1.4.6/chilimusic-1.4.6-setup-x64.exe)（[SHA256 校验值](https://github.com/sawanolin/chilimusic/releases/download/v1.4.6/SHA256SUMS.txt)）。支持 Windows 10 2004 及以上版本和 Windows 11，均为 x64。
2. 运行安装程序。如果提示缺少运行时，请安装 [.NET 8 Desktop Runtime x64](https://dotnet.microsoft.com/zh-cn/download/dotnet/8.0)。电脑端唱片池还需要 [Microsoft Edge WebView2 运行时](https://developer.microsoft.com/microsoft-edge/webview2/)。
3. 从旧版更新时直接覆盖安装，保留曲库、账号设置和队列。第一次使用可以按 <kbd>Ctrl</kbd> + <kbd>O</kbd> 打开音乐文件。

[常见问题](新版说明.md#常见问题) · [快捷操作](新版说明.md#常用操作) · [从源码构建](新版说明.md#从源码构建) · [历史版本](CHANGELOG.md)

---

本页截图来自实际播放的夏日入侵企画《想去海边》和房东的猫、陈婧霏《New Boy》。音乐、歌词与封面归各自权利人所有。

chilimusic 以 [GPL-3.0-or-later](LICENSE.txt) 开源。[第三方组件与致谢](新版说明.md#开源许可与致谢)
