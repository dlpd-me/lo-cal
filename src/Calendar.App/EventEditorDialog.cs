using Calendar.Core.Models;
using Calendar.Core.Services;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace Calendar.App;

/// <summary>
/// 予定の追加・修正ダイアログ。入力欄を <see cref="EventDraft"/> と相互に写すだけで、
/// 検証と予定への変換は Core 側（<see cref="EventDraft.Validate"/> / <see cref="EventDraft.ToEvent"/>）に任せる。
/// </summary>
internal sealed class EventEditorDialog
{
    private readonly EventDraft _draft;
    private readonly IReadOnlyList<CalendarSource> _sources;
    private readonly bool _notificationsEnabled;
    private readonly TimedAlarmInput _timedAlarms;
    private readonly AllDayAlarmInput _allDayAlarms;

    private readonly ComboBox _calendarBox = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _summaryBox = new() { PlaceholderText = "件名" };
    private readonly CheckBox _allDayBox = new() { Content = "終日" };
    private readonly CalendarDatePicker _startDate = new() { DateFormat = "{year.full}/{month.integer}/{day.integer}" };
    private readonly TimePicker _startTime = new() { ClockIdentifier = "24HourClock", MinuteIncrement = 5 };
    private readonly CalendarDatePicker _endDate = new() { DateFormat = "{year.full}/{month.integer}/{day.integer}" };
    private readonly TimePicker _endTime = new() { ClockIdentifier = "24HourClock", MinuteIncrement = 5 };
    private readonly TextBox _locationBox = new() { PlaceholderText = "場所" };
    private readonly TextBox _descriptionBox = new()
    {
        PlaceholderText = "メモ",
        AcceptsReturn = true,
        TextWrapping = TextWrapping.Wrap,
        Height = 80,
    };
    private readonly TextBlock _errorText = new()
    {
        TextWrapping = TextWrapping.Wrap,
        Visibility = Visibility.Collapsed,
    };

    /// <summary>開始を動かしたとき終了を連動させるための、直前の長さ。</summary>
    private TimeSpan _duration;
    private bool _syncing;

    /// <summary>終日へ切り替えたときの内容。終日を外したときに時間指定へ戻すために使う。</summary>
    private AllDaySwitch? _allDaySwitch;

    private EventEditorDialog(EventDraft draft, IReadOnlyList<CalendarSource> sources, bool notificationsEnabled)
    {
        _draft = draft;
        _sources = sources;
        _notificationsEnabled = notificationsEnabled;
        _timedAlarms = new TimedAlarmInput(draft.TimedAlarms);
        _allDayAlarms = new AllDayAlarmInput(draft.AllDayAlarms);
    }

    /// <summary>ダイアログを表示し、保存が押されたら入力を反映した下書きを返す。取り消しなら null。</summary>
    public static async Task<EventDraft?> ShowAsync(
        XamlRoot xamlRoot, EventDraft draft, IReadOnlyList<CalendarSource> sources, bool notificationsEnabled)
    {
        var editor = new EventEditorDialog(draft, sources, notificationsEnabled);
        return await editor.ShowCoreAsync(xamlRoot) ? draft : null;
    }

    private async Task<bool> ShowCoreAsync(XamlRoot xamlRoot)
    {
        if (xamlRoot.Content is FrameworkElement owner)
        {
            _errorText.Foreground = App.ThemeBrush(owner, ThemeColor.Critical, App.Calendar.ColorPreset);
        }

        var dialog = new ContentDialog
        {
            XamlRoot = xamlRoot,
            // ダイアログはウィンドウの明暗を引き継がず OS の設定で描かれるため、合わせる。
            // 揃えないと、プレースホルダーの色が入力欄の面に合わない。
            RequestedTheme = (xamlRoot.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default,
            Title = _draft.IsNew ? "予定を追加" : "予定を修正",
            Content = BuildContent(),
            PrimaryButtonText = "保存",
            CloseButtonText = "キャンセル",
            DefaultButton = ContentDialogButton.Primary,
        };

        dialog.PrimaryButtonClick += (_, args) =>
        {
            ReadInputs();
            if (_draft.Validate() is { } error)
            {
                _errorText.Text = error;
                _errorText.Visibility = Visibility.Visible;
                args.Cancel = true;
            }
        };
        dialog.Opened += (_, _) => _summaryBox.Focus(FocusState.Programmatic);

        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }

    private FrameworkElement BuildContent()
    {
        foreach (var source in _sources)
        {
            _calendarBox.Items.Add(source.Name);
        }

        _calendarBox.SelectedIndex = Math.Max(0, IndexOfSource(_draft.SourceId));
        // 修正ではカレンダーを移せない（CalendarService.SaveEventAsync）。
        _calendarBox.IsEnabled = _draft.IsNew;

        _summaryBox.Text = _draft.Summary;
        _locationBox.Text = _draft.Location;
        _descriptionBox.Text = _draft.Description;
        _allDayBox.IsChecked = _draft.IsAllDay;
        _startDate.Date = new DateTimeOffset(_draft.Start.Date);
        _startTime.SelectedTime = _draft.Start.TimeOfDay;
        _endDate.Date = new DateTimeOffset(_draft.End.Date);
        _endTime.SelectedTime = _draft.End.TimeOfDay;
        _duration = _draft.End - _draft.Start;

        _allDayBox.Checked += (_, _) => OnAllDayChecked();
        _allDayBox.Unchecked += (_, _) => OnAllDayUnchecked();
        _startDate.DateChanged += (_, _) => OnStartChanged();
        _startTime.SelectedTimeChanged += (_, _) => OnStartChanged();
        _endDate.DateChanged += (_, _) => RememberDuration();
        _endTime.SelectedTimeChanged += (_, _) => RememberDuration();

        var grid = new Grid { RowSpacing = 8, ColumnSpacing = 8, MinWidth = 400 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var row = 0;
        AddRow(grid, ref row, "カレンダー", _calendarBox);
        AddRow(grid, ref row, "件名", _summaryBox);
        AddRow(grid, ref row, string.Empty, _allDayBox);
        AddRow(grid, ref row, "開始", _startDate, _startTime);
        AddRow(grid, ref row, "終了", _endDate, _endTime);
        var alarms = new StackPanel();
        alarms.Children.Add(_timedAlarms.Panel);
        alarms.Children.Add(_allDayAlarms.Panel);
        AddRow(grid, ref row, "通知", alarms);
        AddRow(grid, ref row, "場所", _locationBox);
        AddRow(grid, ref row, "メモ", _descriptionBox);

        var panel = new StackPanel { Spacing = 8 };
        panel.Children.Add(grid);

        if (!_notificationsEnabled)
        {
            panel.Children.Add(Hint("予定の通知は、設定画面の「通知」でオフになっています。"));
        }

        if (_draft.Alarms.Count > (_draft.IsAllDay ? AlarmPlanner.MaxAllDay : AlarmPlanner.MaxTimed))
        {
            panel.Children.Add(Hint(
                $"取り込んだ通知が {_draft.Alarms.Count} 件あります（{string.Join("、", _draft.Alarms.Select(a => a.Describe(_draft.IsAllDay)))}）。" +
                "通知を変えると、選んだものだけになります。"));
        }

        if (_draft.IsSeries)
        {
            panel.Children.Add(Hint("繰り返し予定のため、シリーズ全体（初回の日時）を修正します。"));
        }

        if (!_draft.IsNew && FindSource(_draft.SourceId) is { HasSubscription: true, UpdateMode: not CalendarUpdateMode.Incremental })
        {
            panel.Children.Add(Hint("このカレンダーは購読ファイルと同期しているため、次の取り込みで修正が失われることがあります。"));
        }

        panel.Children.Add(_errorText);
        ApplyAllDay();
        return new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    }

    private static TextBlock Hint(string text) => new()
    {
        Text = text,
        FontSize = 12,
        Opacity = 0.7,
        TextWrapping = TextWrapping.Wrap,
    };

    private static void AddRow(Grid grid, ref int row, string label, FrameworkElement input, FrameworkElement? extra = null)
    {
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetRow(text, row);
        grid.Children.Add(text);

        Grid.SetRow(input, row);
        Grid.SetColumn(input, 1);
        if (extra is null)
        {
            Grid.SetColumnSpan(input, 2);
        }
        else
        {
            input.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetRow(extra, row);
            Grid.SetColumn(extra, 2);
            grid.Children.Add(extra);
        }

        grid.Children.Add(input);
        row++;
    }

    private void OnAllDayChecked()
    {
        var change = _draft.SwitchToAllDay(ReadStart(), ReadEnd());
        _allDaySwitch = change;
        SetRange(
            change.First.ToDateTime(TimeOnly.FromDateTime(change.TimedStart)),
            change.Last.ToDateTime(TimeOnly.FromDateTime(change.TimedEnd)));
        ApplyAllDay();
    }

    private void OnAllDayUnchecked()
    {
        if (_allDaySwitch is { } change)
        {
            var (start, end) = _draft.SwitchToTimed(
                change, DateOnly.FromDateTime(ReadStart()), DateOnly.FromDateTime(ReadEnd()));
            SetRange(start, end);
            _allDaySwitch = null;
        }

        ApplyAllDay();
    }

    /// <summary>開始と終了の入力欄を、連動させずにまとめて書き換える。</summary>
    private void SetRange(DateTime start, DateTime end)
    {
        _syncing = true;
        try
        {
            _startDate.Date = new DateTimeOffset(start.Date);
            _startTime.SelectedTime = start.TimeOfDay;
            _endDate.Date = new DateTimeOffset(end.Date);
            _endTime.SelectedTime = end.TimeOfDay;
        }
        finally
        {
            _syncing = false;
        }

        _duration = end - start;
    }

    private void ApplyAllDay()
    {
        var allDay = _allDayBox.IsChecked == true;
        _startTime.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
        _endTime.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
        _timedAlarms.Panel.Visibility = allDay ? Visibility.Collapsed : Visibility.Visible;
        _allDayAlarms.Panel.Visibility = allDay ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>開始を動かしたら、長さを保ったまま終了も動かす。</summary>
    private void OnStartChanged()
    {
        if (_syncing)
        {
            return;
        }

        _syncing = true;
        try
        {
            var end = ReadStart() + _duration;
            _endDate.Date = new DateTimeOffset(end.Date);
            _endTime.SelectedTime = end.TimeOfDay;
        }
        finally
        {
            _syncing = false;
        }

        NoteTimedInput();
    }

    private void RememberDuration()
    {
        if (!_syncing)
        {
            _duration = ReadEnd() - ReadStart();
            NoteTimedInput();
        }
    }

    /// <summary>時間指定で変えた日時を下書きへ伝える。終日の間の変更は、終日を外すときに伝わる。</summary>
    private void NoteTimedInput()
    {
        if (_allDayBox.IsChecked != true)
        {
            _draft.NoteTimedInput(ReadStart(), ReadEnd());
        }
    }

    private DateTime ReadStart() =>
        (_startDate.Date?.Date ?? _draft.Start.Date) + (_startTime.SelectedTime ?? TimeSpan.Zero);

    private DateTime ReadEnd() =>
        (_endDate.Date?.Date ?? _draft.End.Date) + (_endTime.SelectedTime ?? TimeSpan.Zero);

    private void ReadInputs()
    {
        if (_draft.IsNew && _calendarBox.SelectedIndex >= 0 && _calendarBox.SelectedIndex < _sources.Count)
        {
            _draft.SourceId = _sources[_calendarBox.SelectedIndex].Id;
        }

        _draft.Summary = _summaryBox.Text;
        _draft.Location = _locationBox.Text;
        _draft.Description = _descriptionBox.Text;
        _draft.IsAllDay = _allDayBox.IsChecked == true;
        _draft.Start = _draft.IsAllDay ? ReadStart().Date : ReadStart();
        _draft.End = _draft.IsAllDay ? ReadEnd().Date : ReadEnd();
        _draft.TimedAlarms = _timedAlarms.Read();
        _draft.AllDayAlarms = _allDayAlarms.Read();
    }

    private int IndexOfSource(string sourceId)
    {
        for (var i = 0; i < _sources.Count; i++)
        {
            if (_sources[i].Id == sourceId)
            {
                return i;
            }
        }

        return -1;
    }

    private CalendarSource? FindSource(string sourceId) => _sources.FirstOrDefault(s => s.Id == sourceId);
}
