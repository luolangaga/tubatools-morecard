# 给 MoreCard 增加一种新宠物

宠物系统刻意把「卡片界面」和「物种」分开：

| 类型 | 目录 | 负责什么 |
| --- | --- | --- |
| `IPetSpecies` | `src/MoreCard/Core/Pets/IPetSpecies.cs` | 一个新宠物需要提供的全部能力 |
| `PetSpeciesBase` | `src/MoreCard/Core/Pets/PetSpeciesBase.cs` | 可以复用的通用衰减、三种数值夹取、四种常规动作与拒绝规则 |
| `MosaicCatSpecies` | `src/MoreCard/Core/Pets/MosaicCatSpecies.cs` | 第一只宠物：动作表、口吻和等级称号 |
| `PetEngine` | `src/MoreCard/Core/Pets/PetEngine.cs` | 结算时间、调用物种规则、保证被拒绝的动作不改状态 |
| `PetSpeciesRegistry` | `src/MoreCard/Core/Pets/PetSpeciesRegistry.cs` | 注册/查找物种，拒绝重复 ID |
| `PetWidgetView` | `src/MoreCard/Ui/WidgetViews.cs` | 小卡：只显示会动的物种像素角色，不显示文字 |
| `PetBigWidgetView` | `src/MoreCard/Ui/WidgetViews.cs` | 大卡：按 `Actions` 生成按钮，显示通用的生命/饱食/心情、对话与经验 |
| `PetSaveStore` | `src/MoreCard/Core/Pets/PetSaveStore.cs` | 原子写入 JSON；遇到损坏或未注册物种时先隔离旧存档 |

## 最小示例

下面这只柯基复用了通用规则，只改了 ID、名字、文案和动作数值；没有改任何卡片界面代码：

```csharp
using MoreCard.Core.Pets;

public sealed class CorgiSpecies : PetSpeciesBase
{
    private static readonly IReadOnlyList<PetActionDefinition> CareActions =
    [
        new("feed", "喂骨头", "饱食 +24，心情 +5，生命 +2", "🦴",
            new PetStatDelta(Health: 2, Satiety: 24, Mood: 5), Experience: 6),
        new("play", "接飞盘", "心情 +20，饱食 -9，生命 -1", "🥏",
            new PetStatDelta(Health: -1, Satiety: -9, Mood: 20), Experience: 9),
        new("pet", "揉肚子", "心情 +8，生命 +1", "🧡",
            new PetStatDelta(Health: 1, Mood: 8), Experience: 4),
        new("nap", "趴一会儿", "生命 +12，饱食 -5，心情 +3", "☁️",
            new PetStatDelta(Health: 12, Satiety: -5, Mood: 3), Experience: 7)
    ];

    public override string Id => "corgi";
    public override string DisplayName => "短腿柯基";
    public override string Tagline => "跑起来像一颗小面包，最喜欢接飞盘。";
    public override string DefaultPetName => "面包";
    public override IReadOnlyList<PetActionDefinition> Actions => CareActions;

    // 如果新宠物需要别的成长速度，可以覆盖 Rules：
    // public override PetRules Rules { get; } = new() { SatietyDecayPerHour = 4.5 };

    protected override string SuccessMessage(PetActionDefinition action, PetState state) => action.Id switch
    {
        "feed" => "咔嚓咔嚓，小面包吃得很香。",
        "play" => "飞盘接住了！快再扔一次！",
        "pet" => "小面包翻过身，把肚子交给你。",
        "nap" => "柯基把下巴搁在爪子上，闭上眼睛。",
        _ => "它摇了摇圆圆的尾巴。"
    };

    public override string GetStatusMessage(PetState state) => GetCondition(state) switch
    {
        PetCondition.Critical => "我没力气了……先照顾我一下好吗？",
        PetCondition.Hungry => "饭碗空啦，有没有小肉干？",
        PetCondition.Lonely => "飞盘都在等你了，陪我跑一圈吧！",
        PetCondition.Tired => "跑累了，想在你脚边趴一会儿。",
        PetCondition.Thriving => "今天超有精神，出发去玩吧！",
        _ => "我在门口等你回来啦。"
    };
}
```

然后只在 `PetSpeciesRegistry.CreateDefault()` 注册：

```csharp
registry.Register(new CorgiSpecies());
```

## 自定义更彻底怎么办

如果新宠物连动作都不是「喂 / 玩 / 摸 / 睡」，直接实现 `IPetSpecies`：

- `CreateInitialState`：返回带正确 `SpeciesId` 的初始 `PetState`，三项数值约定在 0–100。
- `Advance`：只应用传入的 `elapsed`；`PetEngine` 已经处理了时钟回拨和 `Rules.OfflineCap`。如果自定义规则想把离线衰减设成 2 小时，就在 `Rules` 中覆盖。
- `ApplyAction`：返回 `PetActionOutcome`。被拒绝时 `Applied=false` 且保持原状态；有效时给出新状态与 `AppliedDelta`。经验与升级判断可以直接沿用 `PetSpeciesBase`。
- `GetCondition`、`GetStatusMessage`、`GetLevelTitle`：提供符合新角色口吻的标签和句子。

UI 层现在只用 `Actions` 的 `Id/Label/Hint/Icon/Effects/Experience` 字段，未知动作 ID 也同样能走 `PetEngine.Perform`。如果新物种要有自己的像素画，需要为 `PetWidgetView` 增加对应角色渲染器；不要把新宠物名字硬编码进结算逻辑。当前大卡的动作按钮在构造时按默认物种生成；切换多物种时，重建大卡或给 `PetBigWidgetView` 增加物种切换信号即可。

动作定义另外带 `CoinDelta` 与 `SnackDelta` 两个可选属性（默认 0）：`MosaicCatSpecies` 的喂食设置 `SnackDelta = -1`（没有小鱼干或饱食已满会拒绝），才艺表演设置 `CoinDelta = 8`。`PetState` 里的 `Coins` / `SnackCount` 与 `PetRules.InitialCoins` / `InitialSnacks` / `SnackPrice` 一起驱动大卡里的金币与补货按钮；`PetEngine.BuySnack(now)` 负责花金币补货。新物种不需要经济系统时保持默认即可。

## 选择/切换多个宠物

`PetSpeciesRegistry` 已经维护 `All` 和 `TryGet`。要允许用户切换，可做一个顶部物种选择器，选择后使用 `species.CreateInitialState` 或已有存档创建 `PetEngine`。注意当前 `PetSaveStore` 是**单个当前宠物存档**；若要做多个宠物同时养成，需要把存储结构改成按物种 ID 分桶的文档，同时保留版本迁移。
