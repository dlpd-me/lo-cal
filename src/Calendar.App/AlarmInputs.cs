using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace Calendar.App;

/// <summary>
/// 時間指定の予定の通知の入力欄（プルダウン 2 つ）。予定ダイアログと設定画面で共通に使う。
/// 触っていなければ、読み込んだ内容（上限より多い取り込みの通知を含む）をそのまま返す。
/// </summary>
internal sealed class TimedAlarmInput
{
    private readonly IReadOnlyList<EventAlarm> _loaded;
    private readonly List<(ComboBox Box, IReadOnlyList<AlarmChoice> Choices)> _boxes = new();
    private bool _touched;

    public TimedAlarmInput(IReadOnlyList<EventAlarm> alarms)
    {
        _loaded = alarms;
        for (var i = 0; i < AlarmPlanner.MaxTimed; i++)
        {
            var current = i < alarms.Count ? alarms[i] : null;
            var choices = AlarmChoices.Timed(current);
            var box = new ComboBox
            {
                ItemsSource = choices.Select(c => c.Label).ToList(),
                SelectedIndex = choices.ToList().FindIndex(c => c.Alarm == current),
                MinWidth = 130,
            };
            AutomationProperties.SetName(box, $"通知 {i + 1}");
            box.SelectionChanged += (_, _) =>
            {
                _touched = true;
                Changed?.Invoke();
            };
            _boxes.Add((box, choices));
            Panel.Children.Add(box);
        }
    }

    public event Action? Changed;

    public StackPanel Panel { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 8 };

    public IReadOnlyList<EventAlarm> Read() => !_touched
        ? _loaded
        : _boxes.Select(b => b.Choices[Math.Max(0, b.Box.SelectedIndex)].Alarm)
            .OfType<EventAlarm>().Distinct().ToArray();
}

/// <summary>終日の予定の通知の入力欄（「なし・当日・前日」と時刻）。使い方は <see cref="TimedAlarmInput"/> と同じ。</summary>
internal sealed class AllDayAlarmInput
{
    private readonly IReadOnlyList<EventAlarm> _loaded;
    private readonly EventAlarm? _current;
    private readonly ComboBox _dayBox = new() { MinWidth = 130 };
    private readonly TimePicker _timePicker = new() { ClockIdentifier = "24HourClock", MinuteIncrement = 5 };
    private bool _touched;

    public AllDayAlarmInput(IReadOnlyList<EventAlarm> alarms)
    {
        _loaded = alarms;
        _current = alarms.Count > 0 ? alarms[0] : null;

        var time = AlarmChoices.DefaultAllDayTime;
        if (_current is not null && AlarmChoices.TryGetDayAndTime(_current, out _, out var currentTime))
        {
            time = currentTime;
        }

        var choices = AlarmChoices.AllDay(_current, time);
        _dayBox.ItemsSource = choices.Select(c => c.Label).ToList();
        _dayBox.SelectedIndex = choices.ToList().FindIndex(c => c.Alarm == _current);
        _timePicker.SelectedTime = time;
        AutomationProperties.SetName(_dayBox, "終日の通知の日");
        AutomationProperties.SetName(_timePicker, "終日の通知の時刻");
        UpdateTimeVisibility();

        _dayBox.SelectionChanged += (_, _) =>
        {
            UpdateTimeVisibility();
            OnTouched();
        };
        _timePicker.SelectedTimeChanged += (_, _) => OnTouched();
        Panel.Children.Add(_dayBox);
        Panel.Children.Add(_timePicker);
    }

    public event Action? Changed;

    public StackPanel Panel { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 8 };

    public IReadOnlyList<EventAlarm> Read()
    {
        if (!_touched)
        {
            return _loaded;
        }

        var choices = AlarmChoices.AllDay(_current, _timePicker.SelectedTime ?? AlarmChoices.DefaultAllDayTime);
        return choices[Math.Max(0, _dayBox.SelectedIndex)].Alarm is { } alarm ? new[] { alarm } : Array.Empty<EventAlarm>();
    }

    private void OnTouched()
    {
        _touched = true;
        Changed?.Invoke();
    }

    /// <summary>時刻は「当日」「前日」のときだけ選べる。</summary>
    private void UpdateTimeVisibility() =>
        _timePicker.Visibility = _dayBox.SelectedIndex is 1 or 2 ? Visibility.Visible : Visibility.Collapsed;
}
