# 图吧工具箱 CE · 更多卡片（Tubatools.MoreCard）

为图吧工具箱 CE 提供三张独立小组件，不会添加内置工具或搜索入口。

## 三张小组件

- **图片卡片**：导入本地图片/GIF，可一次多选；可横向拖动切换，也可设置 2–30 秒自动轮播间隔，并可单独删除某张轮播图片。切换使用 WinUI 3 原生 `Storyboard` + `DoubleAnimation` 驱动 `CompositeTransform` 和 `Opacity`，做 640 ms 的非线性卡片转移切换（新卡滑入、放大回正，旧卡反方向缩小淡出）。
- **视频卡片**：本地视频小卡静音循环播放，大卡带声音、进度条与播放控制。
- **马赛克小猫**：小卡显示动画像素猫，并预览生命 / 饱食 / 心情 / 金币数值；点开后在大卡显示状态、对话和照顾按钮。
  - 喂食/陪玩/摸摸/打盹/才艺表演，带动作与数值气泡反馈；
  - 金币系统：初始 40 金币、2 条小鱼干；才艺表演赚 8 金币，补货一条 5 金币，喂食消耗小鱼干。

## 交互

- 三张卡整卡铺满、默认无标题。
- **左键**在宿主原生放大层展开大卡；点击大卡外或按 `Esc` 关闭。
- **右键**卡片打开配置菜单：导入/选择图片视频、设置轮播间隔、删除轮播图片、从选中的图片开始轮播、固定到桌面、移除小组件等。
- 图片小卡和大卡都支持**左右拖动切换**；拖动未超过阈值会自动回弹，拖动超过阈值则按方向切到上/下一张。
- 固定到桌面后，右下角保留宿主缩放手柄，可以拖拽调整大小。
- 卡片内容展开前会先准备好全幅布局，让宿主的放大过渡更平滑。

## 环境与构建

- 需要集成 PluginSdk 2.5.0 原生小组件接口的工具箱。仅更新插件无法让旧宿主支持该接口。构建时若 NuGet 尚未发布 2.5.0，请把本地 SDK 包目录添加为 NuGet 源。
- .NET SDK `10.0.400`（见 [global.json](global.json)）与 Windows App SDK 2.6.4。

```powershell
dotnet build src\MoreCard\MoreCard.csproj -c Release
dotnet test tests\MoreCard.Core.Tests\MoreCard.Core.Tests.csproj -c Release
dotnet pack src\MoreCard\MoreCard.csproj -c Release -o artifacts
```

打包得到 `artifacts\Tubatools.MoreCard.1.0.3.nupkg`，在桌面开发版的插件页安装/更新后重启宿主即可。完整使用说明见 [src/MoreCard/README.md](src/MoreCard/README.md)。

## 目录

| 路径 | 内容 |
| --- | --- |
| `src/MoreCard/Core/Media` | 图片/视频文件头校验、持久化媒体库 |
| `src/MoreCard/Core/Pets` | 宠物规则引擎、存档与可扩展物种定义 |
| `src/MoreCard/Ui` | 三张卡片的 XAML 内容、动画与原生菜单 |
| `tests/MoreCard.Core.Tests` | 核心单元测试（45 项） |
| `docs/EXTENDING_PETS.md` | 新增宠物物种的指南 |

## 架构说明

MoreCard 使用 SDK 2.5.0 的 IPluginHost.RegisterWidget 注册图片、视频与小猫。由宿主管理布局、点击展开、收回、固定和移除。WidgetViews.cs 在隐藏或被最大化窗口完全遮挡时暂停轮播、动图、视频和宠物刷新。WidgetMenu.cs 提供媒体导入与选择。无需启动钩子或 fullTrust。

## 许可

[MIT](LICENSE)
