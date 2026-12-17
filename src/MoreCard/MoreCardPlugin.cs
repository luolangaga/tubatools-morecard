using TubaWinUi3.PluginSdk;
using MoreCard.Ui;

namespace MoreCard;

public sealed class MoreCardPlugin : ITubaPlugin
{
    public void Register(IPluginHost host)
    {
        host.RegisterWidget(new()
        {
            Id = "image-card", Name = "图片卡片", FullBleed = true,
            ExpandOnTap = false,
            CreateView = context => new ImageWidgetView(context.DataDirectory, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "video-card", Name = "视频卡片", FullBleed = true,
            CreateView = context => new VideoWidgetView(context.DataDirectory, context.IsExpanded)
        });
        host.RegisterWidget(new()
        {
            Id = "pet-card", Name = "马赛克小猫", FullBleed = true,
            CreateView = context => context.IsExpanded
                ? new PetBigWidgetView(context.DataDirectory)
                : new PetWidgetView(context.DataDirectory)
        });
    }
}
