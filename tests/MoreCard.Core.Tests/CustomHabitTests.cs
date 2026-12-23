using System.Text.Json;
using System.Security.Cryptography;
using System.Text;
using MoreCard.Core.Routines;
namespace MoreCard.Core.Tests;
public sealed class CustomHabitTests
{
    private static readonly DateOnly Today=new(2026,12,24);
    [Fact] public async Task ExistingV131FileLoadsAndEditsInPlace()
    {
        using var tmp=new TempDirectory();const string instance="v131-existing";
        var key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance))).ToLowerInvariant();
        var path=tmp.File("habits/"+key+".json");
        await File.WriteAllTextAsync(path,"""{"tracks":[{"target":8,"days":{"2026-12-23":{"count":8,"goal":8},"2026-12-24":{"count":4,"goal":8}}},{"target":1,"days":{}},{"target":1,"days":{}}]}""");
        var file=RoutineFile<HabitBook>.Open(tmp.Path,"habits",instance);var loaded=await file.Read();
        Assert.Equal(new[]{"喝水","运动","学习"},loaded.Visible().Select(i=>loaded.Tracks[i].Title(i)));
        var saved=await file.Change(s=>s.SaveHabit(0,"练钢琴","分钟",45,null,Today));var t=saved.Tracks[0];
        Assert.Equal(new HabitDay(8,8),t.Day(Today.AddDays(-1)));Assert.Equal(new HabitDay(4,45),t.Day(Today));
        Assert.Equal(1,t.Streak(Today));Assert.Equal(45,t.Day(Today.AddDays(1)).Goal);
        var disk=JsonSerializer.Deserialize<HabitBook>(await File.ReadAllTextAsync(path),new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal("练钢琴",disk.Tracks[0].Name);Assert.Equal("分钟",disk.Tracks[0].Unit);Assert.Equal(4,disk.Tracks[0].Day(Today).Count);
    }
    [Fact] public void AddAndEditSupportsArbitraryNamesCountsAndUnits()
    {
        var s=new HabitBook().SaveHabit(null," 阅读 "," 页 ",150,32,Today);Assert.Equal(4,s.Visible().Length);
        var t=s.Tracks[3];Assert.Equal("阅读",t.Name);Assert.Equal("页",t.Unit);Assert.Equal(new HabitDay(32,150),t.Day(Today));
        var next=s.SaveHabit(3,"散步","步",8000,3216,Today);Assert.Equal(new HabitDay(3216,8000),next.Tracks[3].Day(Today));
        Assert.Equal(3217,next.Adjust(3,Today,1).Tracks[3].Day(Today).Count);
    }
    [Fact] public void ArchiveRestoreKeepsOldSlotCountHistoryAndStreak()
    {
        var start=new HabitBook().SaveHabit(null,"拉伸","组",3,3,Today);
        var archive=start.Archive(3,true);Assert.DoesNotContain(3,archive.Visible());Assert.Same(archive,archive.Adjust(3,Today,1));
        var add=archive.SaveHabit(null,"跑步","次",1,0,Today);Assert.Equal("跑步",add.Tracks[4].Name);
        var restored=add.Archive(3,false);Assert.Equal("拉伸",restored.Tracks[3].Name);Assert.Equal(1,restored.Tracks[3].Streak(Today));
        Assert.Equal(new HabitDay(3,3),restored.Tracks[3].Day(Today));
    }
    [Fact] public void EditUnchangedCountMergesOtherFacesCheckIn()
    {
        var s=new HabitBook().Adjust(0,Today,1).SaveHabit(0,"饮水","杯",12,null,Today);
        Assert.Equal(1,s.Tracks[0].Day(Today).Count);
        Assert.Equal(0,s.SaveHabit(0,"饮水","杯",12,0,Today).Tracks[0].Day(Today).Count);
    }
    [Fact] public void RejectsInvalidValuesAndPreservesHiddenLastHabit()
    {
        var s=new HabitBook();foreach(var i in s.Visible())s=s.Archive(i,true);Assert.Empty(s.Visible());Assert.Equal(3,s.Tracks.Length);
        Assert.Same(s,s.SaveHabit(null,"","页",10,1,Today));Assert.Same(s,s.SaveHabit(null,"阅读","",10,0,Today));
        Assert.Same(s,s.SaveHabit(null,"阅读","页",0,0,Today));Assert.Same(s,s.SaveHabit(null,"阅读","页",10,-1,Today));
        Assert.Same(s,s.SaveHabit(null,"阅读","页",10000,0,Today));Assert.Single(s.Archive(0,false).Visible());
    }
}
