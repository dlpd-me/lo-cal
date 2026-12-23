namespace Calendar.Core.Models;

/// <summary>購読ファイルの内容をマスタへ反映する方式。</summary>
public enum CalendarUpdateMode
{
    /// <summary>
    /// 増分更新。購読ファイルに含まれる予定だけを UID キーで追加・更新する。
    /// 購読ファイルが差分のみを含む運用に対応するため、削除は反映しない（削除は手動）。
    /// </summary>
    Incremental,

    /// <summary>
    /// 同期。購読ファイルを正本として全置換する。購読ファイルから消えた予定は削除される。
    /// </summary>
    Sync,

    /// <summary>
    /// 期間内同期。購読ファイルに含まれる予定の始期〜終期を期間とし、その期間内に始まる予定だけを
    /// 購読ファイルと同期する（追加・更新・削除）。期間外の予定には手を付けない。
    /// </summary>
    PeriodSync,
}

/// <summary>
/// カレンダー 1 件。
/// 予定の正本（マスタ）は常にアプリが管理する ICS ファイル（<see cref="Path"/>）で、
/// 外部ファイルを <see cref="WatchPath"/> に指定すると、その更新を検知して
/// <see cref="UpdateMode"/> に従いマスタへ取り込む。
/// </summary>
public sealed class CalendarSource
{
    public required string Id { get; init; }

    public required string Name { get; set; }

    /// <summary>マスタ ICS のパス（アプリ管理）。</summary>
    public required string Path { get; set; }

    /// <summary>購読する外部 ICS ファイルのパス。未設定ならマスタのみで運用する。</summary>
    public string? WatchPath { get; set; }

    public CalendarUpdateMode UpdateMode { get; set; } = CalendarUpdateMode.Incremental;

    /// <summary>
    /// 最後に取り込んだ購読ファイルの内容ハッシュ。
    /// 同じ内容を起動のたびに取り込み直さないため、および増分更新で手動削除した予定が
    /// 再起動で復活しないために保持する。
    /// </summary>
    public ulong LastImportHash { get; set; }

    /// <summary>
    /// 最後に取り込んだ購読ファイルの更新日時とサイズ。
    /// 内容ハッシュはファイル全体を読まないと出せないため、まずこのメタデータで
    /// 変化の有無を判定し、一致していれば読み取り自体を省く。
    /// </summary>
    public DateTime LastImportWriteUtc { get; set; }

    public long LastImportLength { get; set; } = -1;

    public string ColorHex { get; set; } = "#0067C0";

    public bool IsVisible { get; set; } = true;

    public bool IsHolidayCalendar { get; set; }

    /// <summary>取り込んだ予定に付いている通知を鳴らすか。</summary>
    public bool RingImportedAlarms { get; set; } = true;

    /// <summary>取り込んだ予定に通知が無いとき、既定の通知を当てるか。</summary>
    public bool ApplyDefaultAlarms { get; set; }

    /// <summary>購読設定を持つか。</summary>
    public bool HasSubscription => !string.IsNullOrWhiteSpace(WatchPath);

    public static string NewId() => Guid.NewGuid().ToString("n");
}
