using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>通知の入力欄の選択肢 1 つ。<paramref name="Alarm"/> が null なら「なし」。</summary>
public sealed record AlarmChoice(EventAlarm? Alarm, string Label);

/// <summary>
/// 予定ダイアログと設定画面の、通知の入力欄に出す選択肢。
/// 取り込んだ予定には選択肢に無い時間（10 時間前、日時の指定など）が付いていることがあるので、今の値は必ず選べるようにする。
/// </summary>
public static class AlarmChoices
{
    /// <summary>終日の予定の通知を初めて付けるときの時刻。</summary>
    public static readonly TimeSpan DefaultAllDayTime = TimeSpan.FromHours(9);

    /// <summary>時間指定の予定の選択肢。「なし」、開始時刻〜1 日前、一覧に無い今の値。</summary>
    public static IReadOnlyList<AlarmChoice> Timed(EventAlarm? current)
    {
        var choices = AlarmPlanner.TimedChoices.Select(EventAlarm.Before)
            .Select(a => new AlarmChoice(a, a.Describe(allDay: false)))
            .Prepend(new AlarmChoice(null, "なし"))
            .ToList();
        AddIfMissing(choices, current, allDay: false);
        return choices;
    }

    /// <summary>
    /// 終日の予定の日の選択肢。「なし」「当日」「前日」、当日・前日の時刻で表せない今の値。
    /// 当日と前日は <paramref name="time"/> の時刻で組み立てる。
    /// </summary>
    public static IReadOnlyList<AlarmChoice> AllDay(EventAlarm? current, TimeSpan time)
    {
        var choices = new List<AlarmChoice>
        {
            new(null, "なし"),
            new(EventAlarm.AllDay(previousDay: false, time), "当日"),
            new(EventAlarm.AllDay(previousDay: true, time), "前日"),
        };
        if (current is not null && !TryGetDayAndTime(current, out _, out _))
        {
            AddIfMissing(choices, current, allDay: true);
        }

        return choices;
    }

    /// <summary>終日の予定の通知を「当日・前日 + 時刻」に分ける。表せなければ false。</summary>
    public static bool TryGetDayAndTime(EventAlarm alarm, out bool previousDay, out TimeSpan time)
    {
        previousDay = alarm.Offset < TimeSpan.Zero;
        time = previousDay ? alarm.Offset + TimeSpan.FromDays(1) : alarm.Offset;
        return alarm.At is null && !alarm.FromEnd && time >= TimeSpan.Zero && time < TimeSpan.FromDays(1);
    }

    private static void AddIfMissing(List<AlarmChoice> choices, EventAlarm? current, bool allDay)
    {
        if (current is not null && choices.All(c => c.Alarm != current))
        {
            choices.Add(new AlarmChoice(current, current.Describe(allDay)));
        }
    }
}
