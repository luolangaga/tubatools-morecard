# 图吧工具箱 CE · 更多卡片（Tubatools.MoreCard）

图吧工具箱 CE（桌面开发版 1.9.5）的三张桌面小组件插件。只向「小组件」页添加卡片，**不向「内置工具」或搜索添加任何入口，也不修改宿主源码**。

## 三张小组件

- **图片卡片**：导入本地图片/GIF，可一次多选；导入的图片按 4.5 秒周期轮播，使用 WinUI 3 原生 `Storyboard` + `DoubleAnimation` 驱动 `CompositeTransform` 和 `Opacity`，做 640 ms 的非线性卡片转移切换（新卡从右侧滑入、放大回正，旧卡向左缩小淡出）。
- **视频卡片**：本地视频小卡静音循环播放，大卡带声音、进度条与播放控制。
- **马赛克小猫**：小卡只显示动画像素猫，无文字无徽标；点开后在大卡显示状态、对话和照顾按钮。
  - 喂食/陪玩/摸摸/打盹/才艺表演，带动作与数值气泡反馈；
  - 金币系统：初始 40 金币、2 条小鱼干；才艺表演赚 8 金币，补货一条 5 金币，喂食消耗小鱼干。

## 交互

- 三张卡整卡铺满、默认无标题。
- **左键**在宿主原生放大层展开大卡；点击大卡外或按 `Esc` 关闭。
- **右键**卡片打开配置菜单：导入/选择图片视频、从选中的图片开始轮播、固定到桌面、移除小组件等。
- 固定到桌面后，右下角保留宿主缩放手柄，可以拖拽调整大小。
- 卡片内容展开前会先准备好全幅布局，让宿主的放大过渡更平滑。

## 环境与构建

- 图吧工具箱 CE **桌面开发版 1.9.5**（需要 `ComputerPage` 的新版小组件实现；旧版 1.9.3 不支持）。
- .NET SDK `10.0.400`（见 [global.json](global.json)）与 Windows App SDK 2.6.4。

```powershell
dotnet build src\MoreCard\MoreCard.csproj -c Release
dotnet test tests\MoreCard.Core.Tests\MoreCard.Core.Tests.csproj -c Release
dotnet pack src\MoreCard\MoreCard.csproj -c Release -o artifacts
```

打包得到 `artifacts\Tubatools.MoreCard.1.0.0.nupkg`，在桌面开发版的插件页安装/更新后重启宿主即可。完整使用说明见 [src/MoreCard/README.md](src/MoreCard/README.md)。

## 目录

| 路径 | 内容 |
| --- | --- |
| `src/MoreCard/Core/Media` | 图片/视频文件头校验、持久化媒体库 |
| `src/MoreCard/Core/Pets` | 宠物规则引擎、存档与可扩展物种定义 |
| `src/MoreCard/Ui` | 三张卡片的 XAML 内容、动画与宿主卡片运行时适配 |
| `tests/MoreCard.Core.Tests` | 核心单元测试（44 项） |
| `docs/EXTENDING_PETS.md` | 新增宠物物种的指南 |

## 架构说明

宿主当前没有公开的“自定义小组件内容”接口。为了让三张卡片铺满内容区但不新增内置工具入口，本插件使用 `fullTrust` 启动钩子，在运行时通过反射适配 `ComputerPage` 的内部成员（`_available`、`_plugins`、`_positions`、`Expand` 等）。这是针对桌面开发版 1.9.5 的运行时适配，**不是公开 SDK 契约**；宿主更新内部成员后可能需要同步调整。相关代码集中在 [`WidgetPatcher.cs`](src/MoreCard/Ui/WidgetPatcher.cs) 和 [`WidgetViews.cs`](src/MoreCard/Ui/WidgetViews.cs)，README 里有更详细的边界说明。

## 许可

[MIT](LICENSE)
