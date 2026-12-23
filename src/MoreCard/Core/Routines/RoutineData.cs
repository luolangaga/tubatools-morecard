using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using MoreCard.Core.Storage;

namespace MoreCard.Core.Routines;

// Both faces address the same document. Mutations are serialized and never published
// to other faces until the atomic on-disk write has succeeded.
internal sealed class RoutineFile<T> where T : class, new()
{
    private static readonly ConcurrentDictionary<string, WeakReference<RoutineFile<T>>> Files = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _gate = new(1);
    private volatile T? _value;
    private readonly string _file;
    private RoutineFile(string file) => _file = file;
    internal static RoutineFile<T> Open(string root, string kind, string instance)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(instance ?? ""))).ToLowerInvariant();
        var file = Path.Combine(Path.GetFullPath(root), kind, key + ".json");
        lock (Files)
        {
            if (Files.TryGetValue(file, out var refValue) && refValue.TryGetTarget(out var live)) return live;
            if (Files.Count > 48)
                foreach (var entry in Files.Where(e => !e.Value.TryGetTarget(out _))) Files.TryRemove(entry.Key, out _);
            var store = new RoutineFile<T>(file);
            Files[file] = new(store);
            return store;
        }
    }
    internal Task<T> Read() => _value is { } v ? Task.FromResult(v) : Change(static s => s);
    internal async Task<T> Change(Func<T,T> update)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var current = _value ??= await AtomicJsonFile.ReadAsync<T>(_file).ConfigureAwait(false) ?? new T();
            var next = update(current);
            if (!ReferenceEquals(next,current))
            {
                await AtomicJsonFile.WriteAsync(_file,next).ConfigureAwait(false);
                _value = next;
            }
            return next;
        }
        finally { _gate.Release(); }
    }
}

internal sealed record FocusLog
{
    public int Minutes { get; init; } = 25;
    public long RemainingTicks { get; init; } = TimeSpan.FromMinutes(25).Ticks;
    public DateTimeOffset? StartedUtc { get; init; }
    public Dictionary<DateOnly,long> Credited { get; init; } = [];
    public int Completed { get; init; }
    public bool Finished => RemainingTicks == 0 && StartedUtc is null;
    public long Duration => TimeSpan.FromMinutes(Math.Clamp(Minutes,1,120)).Ticks;
    private long Elapsed(DateTimeOffset now) => StartedUtc is { } s ? Math.Clamp((now-s).Ticks,0,Math.Clamp(RemainingTicks,0,Duration)) : 0;
    public long Left(DateTimeOffset now) => Math.Clamp(RemainingTicks,0,Duration)-Elapsed(now);
    public FocusLog Start(DateTimeOffset now) => StartedUtc is not null ? this :
        this with { RemainingTicks = Finished ? Duration : Math.Clamp(RemainingTicks,0,Duration), StartedUtc = now.ToUniversalTime() };
    public FocusLog Length(int minutes) => StartedUtc is not null || (!Finished && RemainingTicks != Duration) ? this :
        this with { Minutes = Math.Clamp(minutes,1,120), RemainingTicks = TimeSpan.FromMinutes(Math.Clamp(minutes,1,120)).Ticks };

    // Binary-search the local date boundary on the UTC axis: handles even days on
    // which DST changes at local midnight. Focus sessions are at most two hours.
    private IEnumerable<(DateOnly Date,long Ticks)> Slices(DateTimeOffset now, TimeZoneInfo zone)
    {
        var ticks = Elapsed(now);
        if (ticks == 0 || StartedUtc is not { } start) yield break;
        var end = start.AddTicks(ticks);
        static DateOnly Day(DateTimeOffset t, TimeZoneInfo z) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t,z).DateTime);
        while (start < end)
        {
            var d = Day(start,zone);
            if (Day(end.AddTicks(-1),zone) == d) { yield return (d,(end-start).Ticks); yield break; }
            long a = 0, b = (end-start).Ticks;
            while (b-a>1) { var mid = (a+b)/2; if (Day(start.AddTicks(mid),zone)==d) a=mid; else b=mid; }
            yield return (d,b); start = start.AddTicks(b);
        }
    }
    public int TodayMinutes(DateTimeOffset now, TimeZoneInfo zone)
    {
        var date = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(now,zone).DateTime);
        var total = (Credited?.GetValueOrDefault(date) ?? 0) + Slices(now,zone).Where(s=>s.Date==date).Sum(s=>s.Ticks);
        return (int)TimeSpan.FromTicks(total).TotalMinutes;
    }
    public FocusLog Pause(DateTimeOffset now, TimeZoneInfo zone)
    {
        if (StartedUtc is null) return this;
        var credited = new Dictionary<DateOnly,long>(Credited ?? []);
        foreach (var (date,ticks) in Slices(now,zone)) credited[date] = credited.GetValueOrDefault(date) + ticks;
        var left = Left(now);
        return this with { StartedUtc=null, RemainingTicks=left, Credited=credited, Completed=Completed+(left==0 ? 1 : 0) };
    }
    public FocusLog Settle(DateTimeOffset now, TimeZoneInfo zone) => StartedUtc is not null && Left(now)==0 ? Pause(now,zone) : this;
    public FocusLog Reset(DateTimeOffset now, TimeZoneInfo zone) => Pause(now,zone) with { RemainingTicks = Duration };
}

internal sealed record AgendaItem(Guid Id, DateOnly Date, string Title);
internal sealed record AgendaBook
{
    public AgendaItem[] Items { get; init; } = [];
    internal const int MaxPerDay=16, MaxItems=1536, MaxText=120;
    internal static DateOnly Monday(DateOnly date) => date.AddDays(-((int)date.DayOfWeek+6)%7);
    internal AgendaBook Save(DateOnly date, string text, Guid? id=null)
    {
        var title = string.Join(" ",(text ?? "").Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(title.Length==0 || title.Length>MaxText) return this;
        var list=Items ?? [];
        if(id is { } guid)
        {
            if(!list.Any(e=>e.Id==guid && e.Date==date)) return this;
            return this with { Items = list.Select(e=>e.Id==guid ? e with { Title=title } : e).ToArray() };
        }
        return list.Length>=MaxItems || list.Count(e=>e.Date==date)>=MaxPerDay ? this :
            this with { Items=[..list,new AgendaItem(Guid.NewGuid(),date,title)] };
    }
    internal AgendaBook Delete(Guid id) => (Items ?? []).Any(e=>e.Id==id) ? this with { Items=(Items ?? []).Where(e=>e.Id!=id).ToArray() } : this;
}

internal sealed record HabitDay(int Count,int Goal);
internal sealed record HabitTrack
{
    public int Target { get; init; } = 1;
    // Old 1.3.1 documents contain only Target and Days, in durable slot order.
    public string? Name { get; init; }
    public string? Unit { get; init; }
    public bool Archived { get; init; }
    public Dictionary<DateOnly,HabitDay> Days { get; init; } = [];
    internal string Title(int slot)=>Name ?? (slot switch {0=>"喝水",1=>"运动",2=>"学习",_=>"习惯"});
    internal string UnitText(int slot)=>Unit ?? (slot==0?"杯":"次");
    internal HabitDay Day(DateOnly d) => Days?.GetValueOrDefault(d) ?? new(0,Target);
    internal HabitTrack Adjust(DateOnly d,int delta,int? goal)
    {
        var nextTarget = Math.Clamp(goal ?? Target,1,HabitBook.MaxValue);
        var current=Day(d);
        var day=new HabitDay(Math.Clamp(current.Count+Math.Sign(delta),0,HabitBook.MaxValue),goal.HasValue ? nextTarget : current.Goal);
        var days=new Dictionary<DateOnly,HabitDay>(Days ?? []) { [d]=day };
        return this with { Target=nextTarget, Days=days };
    }
    internal int Streak(DateOnly today)
    {
        bool Done(DateOnly d) => Days is not null && Days.TryGetValue(d,out var item) && item.Count>=Math.Max(1,item.Goal);
        var date=Done(today) ? today : today.AddDays(-1); int n=0;
        while(Done(date)){ n++; if(date==DateOnly.MinValue) break; date=date.AddDays(-1); } return n;
    }
}
internal sealed record HabitBook
{
    internal const int MaxValue=9999, MaxActive=32, MaxSlots=256;
    public HabitTrack[] Tracks { get; init; } = [new(){Target=8}, new(), new()];
    internal int[] Visible() => Enumerable.Range(0,Tracks.Length).Where(i=>!Tracks[i].Archived).ToArray();
    private bool IsActiveSlot(int i)=>i>=0 && i<Tracks.Length && !Tracks[i].Archived;
    private HabitBook Set(int i,HabitTrack t){var tracks=(HabitTrack[])Tracks.Clone();tracks[i]=t;return this with{Tracks=tracks};}
    internal HabitBook Adjust(int index,DateOnly d,int delta=0,int? goal=null)
        => !IsActiveSlot(index)?this:Set(index,Tracks[index].Adjust(d,delta,goal));

    // Stable, never-reused slots preserve legacy history and prevent a late compact-face
    // click or edit from touching a different habit after archiving another entry.
    internal HabitBook SaveHabit(int? slot,string name,string unit,int target,int? count,DateOnly date)
    {
        name=name.Trim();unit=unit.Trim();
        if(name.Length is <1 or >36 || unit.Length is <1 or >8 || target is <1 or >MaxValue || count is <0 or >MaxValue) return this;
        if(slot.HasValue && !IsActiveSlot(slot.Value))return this;
        if(!slot.HasValue && (Tracks.Length>=MaxSlots||Tracks.Count(t=>!t.Archived)>=MaxActive))return this;
        var old=slot is int i?Tracks[i]:new HabitTrack();
        var day=old.Day(date);var days=new Dictionary<DateOnly,HabitDay>(old.Days??[]) { [date]=new(count??day.Count,target) };
        var next=old with {Name=name,Unit=unit,Target=target,Days=days};
        return slot is int idx?Set(idx,next):this with {Tracks=[..Tracks,next]};
    }
    internal HabitBook Archive(int index,bool archive)
        => index<0||index>=Tracks.Length||Tracks[index].Archived==archive||(!archive&&Visible().Length>=MaxActive) ? this :
            Set(index,Tracks[index] with {Archived=archive});
}
