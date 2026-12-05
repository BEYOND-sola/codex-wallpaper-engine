# Codex Wallpaper Engine

在 Windows 版 Codex 中播放 Steam Wallpaper Engine 动态壁纸。点击内容区右下角的三个点，可以预览本机壁纸、手动切换，或将勾选的作品设为五分钟轮换列表。

## 环境

- Windows 10/11 x64，已安装 Codex 桌面端。
- Steam 版 Wallpaper Engine 已启动，壁纸已下载到本机。
- 安装为 Codex 插件需要支持 `codex plugin` 的 Codex CLI。启动脚本使用 Windows PowerShell 和 .NET Framework 4.x 自带的 C# 编译器。

## 显示分辨率与安装

下载 ZIP，解压到希望长期保留的目录。在该目录运行安装脚本，终端会显示当前屏幕的物理分辨率和推荐图标，然后注册插件。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

包内含 1080p、2K（1440p）和 4K（2160p）三套 ChatGPT 结形图标、Wallpaper Engine 旋转图标、X 与彩色署名。插件按 Codex 窗口所在屏幕的短边选择最接近的档位，跨屏时自动切换。壁纸面板中也可查看推荐档位。ChatGPT 图标左移完成后，两侧署名分别沿图标中心轴淡入。使用内置图像显示署名，其他电脑也能显示相同的 Lucida Calligraphy 字形。

## 快速启动

下载并解压 ZIP，在包含本 README 的目录打开 PowerShell，运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1
```

首次运行会在当前用户的本地应用数据目录编译伴侣程序。回到 Codex 后，点击右下角的三个点打开壁纸库。重复运行脚本只保留一个实例。

要创建桌面入口 **Codex-Wallpaper**，在同一目录运行以下命令。以后双击该入口即可先显示银河动画，再打开 Codex。保留解压目录供快捷方式调用。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1 -InstallShortcut
~~~

## 银河启动动画

要在启动 Codex 时观看开场，先启动 Wallpaper Engine，然后在解压目录运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1 -LaunchCodex
```

在蓝紫色的星云与闪烁的远星上，粒子带着渐细的流星尾迹，沿弧线从窗口边缘汇成银河。每颗粒子到位后尾迹消失，星点继续运动，再收拢成 ChatGPT 结形。相同的粒子持续左移和旋转。右侧的 Wallpaper Engine 轮廓由原配色的冰蓝和白色粒子聚成，中间 X 也由星点组成。三个分辨率档位分别调整粒子密度，按窗口的物理像素绘制。图标成形后，当前动态壁纸在约 1.15 秒内淡入。启动时，最后一幕会等待 Codex 主内容区就绪再交接。Codex 已经打开时，可在壁纸库中点击「预览开场」观看完整动画，通过「启动动画」开关控制下次启动是否播放。

从旧版本升级时，先在原壁纸面板点击「退出插件」，再运行新版启动脚本。原有的壁纸勾选和浓度设置会继续使用。

## 安装为 Codex 插件

在解压后的根目录运行以下命令，并保留该目录：

```powershell
codex plugin marketplace add .
codex plugin add codex-wallpaper@wallpaper-engine-local
```

在新会话中说「打开壁纸面板」即可调用插件的启动技能。也可以直接使用上面的启动命令。

## 使用

壁纸面板会根据窗口宽高调整标题、预览区和操作区。窄窗口可纵向滚动。点击右下角的三个点打开壁纸面板，再点原位的三个点返回聊天。

- 搜索壁纸，选中一项进行预览，点击「设为当前壁纸」应用。切换时，新旧壁纸在 Codex 窗口内交叉淡化。
- 勾选多张壁纸并打开「每 5 分钟轮换」。点击「下一张」可立即跳转。
- 在 Wallpaper Engine 修改播放列表后，点击「刷新壁纸库」，选择列表并点「导入」。导入会替换插件当前的勾选项。
- 拖动「壁纸浓度」调整覆盖强度。「返回聊天」或 Esc 收起页面，「退出插件」结束伴侣程序。

## 工作方式与数据

插件通过 Wallpaper Engine 命令行创建独立播放窗口，使用 Windows 窗口层级与透明度将其贴合 Codex。壁纸跟随桌面端主窗口，可用于已有聊天、新聊天和站点页面。切换时短暂同时运行两个播放窗口，显卡负载可能暂时升高。

本仓库不分发壁纸素材。用户设置保存在 `%LOCALAPPDATA%\CodexWallpaper\settings.json`，缩略图和最近查看的预览保存在内存中。

## 排查与卸载

如果找不到壁纸，先确认 Wallpaper Engine 正在运行，并在其库中确认作品已下载，再刷新壁纸库。如果看不到三个点，运行启动命令并切回 Codex 主窗口。

要卸载，先在壁纸页面点击「退出插件」，再运行：

```powershell
codex plugin remove codex-wallpaper@wallpaper-engine-local
codex plugin marketplace remove wallpaper-engine-local
```

本项目是独立的社区工具。

