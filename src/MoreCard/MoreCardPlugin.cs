using TubaWinUi3.PluginSdk;
using MoreCard.Ui;

namespace MoreCard;

public sealed class MoreCardPlugin : ITubaPlugin
{
    public void Register(IPluginHost host)
    {
        host.RegisterWidget(new()
        {
            Id = "wooden-fish-card", Name = "电子木鱼", ExpandOnTap = false,
            CreateView = context => new WoodenFishCard(context.DataDirectory, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "weather-card", Name = "天气", ExpandOnTap = false,
            CreateView = context => new WeatherCard(context.DataDirectory, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "now-playing-card", Name = "正在播放",
            CreateView = context => new NowPlayingCard(context.DataDirectory, context.IsExpanded)
        });
        host.RegisterWidget(new()
        {
            Id = "days-countdown-card", Name = "倒计日", ExpandOnTap = false,
            CreateView = context => new DaysCountdownCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "timer-card", Name = "倒计时", ExpandOnTap = false,
            CreateView = context => new DurationTimerCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "todo-card", Name = "待办", ExpandOnTap = false,
            CreateView = context => new TodoCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "pomodoro-card", Name = "番茄专注", ExpandOnTap = false,
            CreateView = context => new PomodoroCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "today-calendar-card", Name = "今日日历", ExpandOnTap = false,
            CreateView = context => new TodayCalendarCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
        host.RegisterWidget(new()
        {
            Id = "daily-habit-card", Name = "每日习惯", ExpandOnTap = false,
            CreateView = context => new DailyHabitCard(context.DataDirectory, context.InstanceId, context.IsExpanded, context.Expand)
        });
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
            // Use the host title bar for its native drag/reorder gesture in both board and desktop modes.
            Id = "pet-card", Name = "马赛克小猫",
            CreateView = context => context.IsExpanded
                ? new PetBigWidgetView(context.DataDirectory)
                : new PetWidgetView(context.DataDirectory)
        });
    }
}
