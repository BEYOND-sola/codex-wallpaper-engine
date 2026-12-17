# Codex Wallpaper Engine

在 Windows 版 Codex 中播放 Steam Wallpaper Engine 动态壁纸。点击内容区右下角的三个点，可以预览本机壁纸、手动切换，或将勾选的作品设为五分钟轮换列表。

[下载 v2.1.1 安装包](https://github.com/BEYOND-sola/codex-wallpaper-engine/releases/download/v2.1.1/Codex-Wallpaper-Engine-2.1.1.zip) · [发布说明](https://github.com/BEYOND-sola/codex-wallpaper-engine/releases/tag/v2.1.1)

## 2.1.1 面板显示修复

修复壁纸库放大到最终尺寸时偶尔闪烁的问题。插件在缩放期间把面板和动画层都放在壁纸上方，在动画结束前再次检查窗口顺序。收起面板后，Codex 重新获得焦点时会同步恢复三个点的层级，方便立即重开。

## 2.1.0 硬件加速

- 启动动画使用 Direct3D 11 绘制粒子、拖尾、银河和标志。显卡准备好下一帧时，插件才请求绘制，避免动画帧在界面线程上堆积。
- 壁纸库在启动动画结束、窗口稳定后预先创建布局和缩略图。展开和收起由 Windows DirectComposition 缩放同一张窗口画面，按 Esc 可中途收回。GIF 在面板展开后开始播放。
- 使用 Windows 自带的图形接口，无需安装 CUDA。硬件加速不可用时，启动动画回退到 CPU 绘制，面板使用 WPF 缩放。如需排查驱动兼容问题，退出壁纸插件，在 PowerShell 中设置 `$env:CODEX_WALLPAPER_SOFTWARE='1'` 后从同一终端运行 `./codex-wallpaper/Start.ps1`。关闭该终端后设置即失效。

## 2.0.1 更新

- **桌面入口修复**。快捷方式直接启动固定位置的程序，插件版本目录清理后仍可使用。升级时自动合并本插件创建的重复入口。
- **高清图标**。安装时从本机 Codex 读取多尺寸图标，最高支持 256 × 256 像素，避免放大单张小图。
- **更通透的玻璃面板**。减淡中央蒙层，把折射集中在边缘，并保留壁纸名称和开关下方的衬底。

## 2.0 新功能

- **液态玻璃壁纸库**。面板在 Codex 窗口中央展开，宽高各占窗口的 80%。玻璃边缘根据当前壁纸预览模拟折射，高光跟随指针移动。窄窗口自动切换为上下布局。
- **本地动态预览**。优先读取壁纸项目里指定的预览图，缺失时查找同目录的封面。大图按原比例显示，支持暂停和继续播放 GIF。列表保留静态缩略图，只有选中的动图会播放。
- **双向开合动画**。面板从右下角三个点的中心放大，关闭时沿原路缩回。展开途中按 Esc 可直接从当前大小收起。关闭 Windows 动画效果后，面板直接显示或隐藏。
- **银河启动动画**。加粗并延长开场粒子的拖尾，改善银河成形时星点的清晰度。

## 从旧版升级

从 2.0.1 起，解压新版后运行 `Install.ps1` 即可更新桌面入口。若只使用启动脚本，运行一次下方带 `-InstallShortcut` 的命令。安装器会在编译成功后退出旧伴侣程序，替换固定位置的程序，并合并能确认属于本插件的桌面副本。重复运行同一版本时不会重复创建快捷方式。已有登录自启项会同步修复。

## 环境

- Windows 10/11 x64，已安装 Codex 桌面端。
- Steam 版 Wallpaper Engine 已启动，壁纸已下载到本机。
- 安装为 Codex 插件需要支持 `codex plugin` 的 Codex CLI。启动脚本使用 Windows PowerShell 和 .NET Framework 4.x 自带的 C# 编译器。

## 显示分辨率与安装

将 ZIP 解压到新的长期保留目录。请勿直接覆盖旧版源码目录，以免旧面板文件参与编译。在该目录运行安装脚本，终端会显示当前屏幕的物理分辨率和推荐图标，然后注册插件。

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

包内含 1080p、2K（1440p）和 4K（2160p）三套 ChatGPT 结形图标、Wallpaper Engine 旋转图标、X 与彩色署名。插件按 Codex 窗口所在屏幕的短边选择最接近的档位，跨屏时自动切换。壁纸面板中也可查看推荐档位。ChatGPT 图标左移完成后，两侧署名分别沿图标中心轴淡入。使用内置图像显示署名，其他电脑也能显示相同的 Lucida Calligraphy 字形。

## 快速启动

下载并解压 ZIP，在包含本 README 的目录打开 PowerShell，运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1
```

首次运行会在 `%USERPROFILE%\.codex\wallpaper-runtime` 编译伴侣程序。回到 Codex 后，点击右下角的三个点打开壁纸库。重复运行脚本只保留一个实例。

要创建桌面入口 **Codex-Wallpaper**，在同一目录运行以下命令。以后双击该入口即可先显示银河动画，再打开 Codex。快捷方式直接调用本地程序，不依赖插件缓存中的版本目录。高清图标来自本机 Codex 安装包，支持多种桌面缩放尺寸。

~~~powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1 -InstallShortcut
~~~

## 银河启动动画

要在启动 Codex 时观看开场，先启动 Wallpaper Engine，然后在解压目录运行：

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\codex-wallpaper\Start.ps1 -LaunchCodex
```

在蓝紫色的星云与闪烁的远星上，粒子带着渐细的流星尾迹，沿弧线从窗口边缘汇成银河。每颗粒子到位后尾迹消失，星点继续运动，再收拢成 ChatGPT 结形。相同的粒子持续左移和旋转。右侧的 Wallpaper Engine 轮廓由原配色的冰蓝和白色粒子聚成，中间 X 也由星点组成。三个分辨率档位分别调整粒子密度，按窗口的物理像素绘制。图标成形后，当前动态壁纸在约 1.15 秒内淡入。启动时，最后一幕会等待 Codex 主内容区就绪再交接。Codex 已经打开时，可在壁纸库中点击「预览开场」观看完整动画，通过「启动动画」开关控制下次启动是否播放。

## 安装为 Codex 插件

在解压后的根目录运行以下命令，并保留该目录：

```powershell
codex plugin marketplace add .
codex plugin add codex-wallpaper@wallpaper-engine-local
```

在新会话中说「打开壁纸面板」即可调用插件的启动技能。也可以直接使用上面的启动命令。

## 使用

壁纸面板会根据窗口宽高调整标题、预览区和操作区。窄窗口可纵向滚动。点击右下角的三个点打开壁纸面板。点击右上角的关闭按钮、面板外侧或按 Esc 返回聊天。

- 搜索壁纸，选中一项进行预览，点击「设为当前壁纸」应用。切换时，新旧壁纸在 Codex 窗口内交叉淡化。
- 勾选多张壁纸并打开「每 5 分钟轮换」。点击「下一张」可立即跳转。
- 在 Wallpaper Engine 修改播放列表后，点击「刷新壁纸库」，打开「播放列表」，选择列表并点「导入并替换已选壁纸」。导入会替换插件当前的勾选项。
- 拖动「壁纸浓度」调整覆盖强度。在右上角的设置中可预览开场、切换启动动画或退出插件。

## 工作方式与数据

插件通过 Wallpaper Engine 命令行创建独立播放窗口，使用 Windows 窗口层级与透明度将其贴合 Codex。壁纸跟随桌面端主窗口，可用于已有聊天、新聊天和站点页面。切换时短暂同时运行两个播放窗口，显卡负载可能暂时升高。

本仓库不分发壁纸素材。用户设置保存在 `%USERPROFILE%\.codex\wallpaper-runtime\settings.json`，缩略图和最近查看的预览保存在内存中。

## 排查与卸载

如果找不到壁纸，先确认 Wallpaper Engine 正在运行，并在其库中确认作品已下载，再刷新壁纸库。如果看不到三个点，运行启动命令并切回 Codex 主窗口。

要卸载，先在壁纸页面点击「退出插件」，删除桌面上的 Codex-Wallpaper 快捷方式及已有的「Codex 壁纸后台」登录启动项。若要保留设置，请备份上述 settings.json，再移除 wallpaper-runtime 文件夹。最后运行以下命令。

```powershell
codex plugin remove codex-wallpaper@wallpaper-engine-local
codex plugin marketplace remove wallpaper-engine-local
```

本项目是独立的社区工具。

