namespace MoreCard.Core.Pets;

/// <summary>The first registered species: a wholly original mosaic orange kitten.</summary>
public sealed class MosaicCatSpecies : PetSpeciesBase
{
    private static readonly IReadOnlyList<PetActionDefinition> CareActions =
    [
        new("feed", "喂食", "消耗 1 条小鱼干：饱食 +26，心情 +5，生命 +2", "🐟",
            new PetStatDelta(Health: 2, Satiety: 26, Mood: 5), Experience: 6) { SnackDelta = -1 },
        new("play", "陪玩", "毛线球：心情 +22，饱食 -10，生命 -1", "🧶",
            new PetStatDelta(Health: -1, Satiety: -10, Mood: 22), Experience: 9),
        new("pet", "摸摸", "顺顺毛：心情 +7，生命 +1", "💛",
            new PetStatDelta(Health: 1, Satiety: 0, Mood: 7), Experience: 4),
        new("nap", "打盹", "睡一觉：生命 +16，饱食 -6，心情 +4", "💤",
            new PetStatDelta(Health: 16, Satiety: -6, Mood: 4), Experience: 7),
        new("work", "才艺表演", "赚金币：生命 -2，饱食 -6，心情 -2，金币 +8", "🎪",
            new PetStatDelta(Health: -2, Satiety: -6, Mood: -2), Experience: 5) { CoinDelta = 8 }
    ];

    public override string Id => "mosaic-cat";
    public override string DisplayName => "马赛克小猫";
    public override string Tagline => "一块一块拼起来的橘色小猫，最爱小鱼干和毛线球；学会表演后还能自己赚金币。";
    public override string DefaultPetName => "马赛克";
    public override IReadOnlyList<PetActionDefinition> Actions => CareActions;

    protected override string SuccessMessage(PetActionDefinition action, PetState state) => action.Id switch
    {
        "feed" => "小鱼干咔嚓咔嚓！马赛克吃得尾巴都翘起来了。",
        "play" => "毛线球滚起来啦！马赛克追着它满屋跑。",
        "pet" => "呼噜呼噜～马赛克把脑袋往你手心里蹭。",
        "nap" => "马赛克蜷成一个毛球，打了个长长的哈欠。",
        "work" => "马赛克在客厅翻了个跟头，叮当！赚到 8 枚金币。",
        _ => "马赛克开心地喵了一声。"
    };

    public override string GetStatusMessage(PetState state) => GetCondition(state) switch
    {
        PetCondition.Critical => "我有点没力气……可以先喂我一点，再让我休息吗？",
        PetCondition.Hungry => "肚子咕咕叫了，有没有小鱼干？",
        PetCondition.Lonely => "尾巴都垂下来了，陪陪我好不好？",
        PetCondition.Tired => "今天有点累，想靠着你打个盹。",
        PetCondition.Thriving => "今天状态超好，想和你贴贴！",
        _ => "我在这里认真守着你，喵～"
    };

    public override string GetLevelTitle(int level) => level switch
    {
        <= 1 => "新朋友",
        2 => "小跟班",
        3 => "撒娇精",
        4 => "贴心伙伴",
        _ => "元气搭子"
    };
}
