using MoreCard.Core.Routines;
using MoreCard.Core.Storage;

namespace MoreCard.Core.Tests;

public sealed class RoutineCardsTests
{
    private static readonly DateTimeOffset Start=new(2026,12,23,23,50,0,TimeSpan.Zero);
    private static readonly DateOnly D=new(2026,12,23);
    [Fact] public void CrossMidnightFocusCreditsEachLocalDateOnlyOnce()
    {
        var s=new FocusLog().Start(Start);
        Assert.Equal(3,s.TodayMinutes(Start.AddMinutes(13),TimeZoneInfo.Utc));
        s=s.Settle(Start.AddDays(3),TimeZoneInfo.Utc);
        Assert.Equal(10,TimeSpan.FromTicks(s.Credited[D]).TotalMinutes);
        Assert.Equal(15,TimeSpan.FromTicks(s.Credited[D.AddDays(1)]).TotalMinutes);
        Assert.Equal(1,s.Completed);
        Assert.Same(s,s.Settle(Start.AddDays(6),TimeZoneInfo.Utc));
    }
    [Fact] public void PauseResumeResetCreditsActualFocusNotBreaks()
    {
        var running=new FocusLog().Length(15).Start(Start);
        Assert.Equal(15,TimeSpan.FromTicks(running.Left(Start.AddHours(-1))).TotalMinutes);
        var paused=running.Pause(Start.AddMinutes(4),TimeZoneInfo.Utc);
        Assert.Equal(4,paused.TodayMinutes(Start.AddMinutes(4),TimeZoneInfo.Utc));
        Assert.Same(paused,paused.Length(60));
        var resumed=paused.Start(Start.AddMinutes(30));
        var done=resumed.Reset(Start.AddMinutes(33),TimeZoneInfo.Utc);
        Assert.Equal(3,done.TodayMinutes(Start.AddMinutes(33),TimeZoneInfo.Utc));
        Assert.Equal(0,done.Completed); Assert.Equal(done.Duration,done.RemainingTicks);
    }
    [Fact] public void SpringForwardDoesNotAddAnHourToFocus()
    {
        var zone=TimeZoneInfo.FindSystemTimeZoneById("America/New_York");
        var start=new DateTimeOffset(2026,3,8,6,55,0,TimeSpan.Zero);
        var s=new FocusLog().Length(15).Start(start).Settle(start.AddHours(1),zone);
        Assert.Equal(15,s.TodayMinutes(start.AddHours(1),zone));
    }
    [Fact] public void WeekStartsOnMondayEvenAcrossNewYear()
    {
        Assert.Equal(new DateOnly(2026,12,28),AgendaBook.Monday(new DateOnly(2027,1,3)));
        Assert.Equal(new DateOnly(2027,1,4),AgendaBook.Monday(new DateOnly(2027,1,4)));
    }
    [Fact] public void AgendaEditDeleteAndLimitsDoNotMutateAnotherDate()
    {
        var s=new AgendaBook().Save(D,"  小组  会议 ");
        var id=s.Items.Single().Id;
        Assert.Equal("小组 会议",s.Items.Single().Title);
        Assert.Same(s,s.Save(D.AddDays(1),"other",id));
        s=s.Save(D,"复习",id);Assert.Equal("复习",s.Items.Single().Title);
        for(int i=1;i<AgendaBook.MaxPerDay;i++)s=s.Save(D,"短会");
        Assert.Same(s,s.Save(D,"溢出"));Assert.Same(s,s.Save(D,new string('x',AgendaBook.MaxText+1)));
        s=s.Save(D.AddDays(1),"明天").Delete(id);
        Assert.Equal(AgendaBook.MaxPerDay,s.Items.Length);
        Assert.DoesNotContain(s.Items,x=>x.Id==id);
    }
    [Fact] public void HabitGoalChangeNeverRewritesPreviousDays()
    {
        var s=new HabitBook().Adjust(0,D,goal:2).Adjust(0,D,1).Adjust(0,D,1);
        Assert.Equal(1,s.Tracks[0].Streak(D.AddDays(1)));
        s=s.Adjust(0,D.AddDays(1),goal:3).Adjust(0,D.AddDays(1),1);
        Assert.Equal(2,s.Tracks[0].Day(D).Goal);
        Assert.Equal(1,s.Tracks[0].Streak(D.AddDays(1)));
        s=s.Adjust(0,D.AddDays(1),1).Adjust(0,D.AddDays(1),1);
        Assert.Equal(2,s.Tracks[0].Streak(D.AddDays(2)));
        Assert.Equal(0,s.Tracks[0].Streak(D.AddDays(3)));
        Assert.Equal(0,s.Tracks[1].Day(D).Count);
        Assert.Equal(1,s.Adjust(0,D.AddDays(1),-1).Tracks[0].Streak(D.AddDays(1)));
    }
    [Fact] public async Task IndependentInstancesAndConcurrentFacesPersistCorrectly()
    {
        using var temp=new TempDirectory();
        var a=RoutineFile<AgendaBook>.Open(temp.Path,"agenda","a");
        var a2=RoutineFile<AgendaBook>.Open(temp.Path,"agenda","a");
        var b=RoutineFile<AgendaBook>.Open(temp.Path,"agenda","b");
        Assert.Same(a,a2);
        await Task.WhenAll(a.Change(s=>s.Save(D,"first")),a2.Change(s=>s.Save(D,"second")));
        Assert.Equal(2,(await a.Read()).Items.Length); Assert.Empty((await b.Read()).Items);
        var file=Directory.GetFiles(Path.Combine(temp.Path,"agenda"),"*.json").Single();
        Assert.Equal(2,(await AtomicJsonFile.ReadAsync<AgendaBook>(file))!.Items.Length);
    }
    [Fact] public async Task StoredSnapshotsPreserveFocusAndHabitDateKeys()
    {
        using var temp=new TempDirectory();
        var p=temp.File("focus.json");var h=temp.File("habit.json");
        await AtomicJsonFile.WriteAsync(p,new FocusLog().Start(Start).Settle(Start.AddDays(1),TimeZoneInfo.Utc));
        await AtomicJsonFile.WriteAsync(h,new HabitBook().Adjust(2,D,1));
        Assert.Equal(10,TimeSpan.FromTicks((await AtomicJsonFile.ReadAsync<FocusLog>(p))!.Credited[D]).TotalMinutes);
        Assert.Equal(1,(await AtomicJsonFile.ReadAsync<HabitBook>(h))!.Tracks[2].Streak(D));
    }
}
