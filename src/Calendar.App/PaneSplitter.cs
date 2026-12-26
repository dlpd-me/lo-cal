using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace Calendar.App;

/// <summary>
/// 右ペインの幅を変えるための縦スプリッター。
/// WinUI3 には GridSplitter が無いため、依存を増やさず最小限の実装を持つ。
/// ドラッグ量を <see cref="Target"/> 列の幅へ反映する（対象は右側の列を想定）。
/// </summary>
public sealed partial class PaneSplitter : Grid
{
    /// <summary>非ホバー時。透明でもヒットテストは行われる。</summary>
    private static readonly SolidColorBrush Idle = new(Color.FromArgb(0, 0, 0, 0));

    private bool _dragging;
    private double _startWidth;

    public PaneSplitter()
    {
        Width = 6;
        // Background が null だとヒットテスト対象外になるため、透明で敷いておく。
        Background = Idle;

        // ポインタ座標を自前で追うより水平方向のマニピュレーションに任せる方が、
        // ポインタキャプチャと座標系の扱いが安定する。
        ManipulationMode = ManipulationModes.TranslateX;
        ManipulationStarted += OnManipulationStarted;
        ManipulationDelta += OnManipulationDelta;
        ManipulationCompleted += OnManipulationCompleted;

        PointerEntered += OnPointerEntered;
        PointerExited += OnPointerExited;
    }

    /// <summary>幅を変更する列。右ペインの ColumnDefinition を割り当てる。</summary>
    public ColumnDefinition? Target { get; set; }

    public double MinTargetWidth { get; set; } = 220;

    public double MaxTargetWidth { get; set; } = 640;

    /// <summary>ホバー・ドラッグ中に表示する色。</summary>
    public Brush? HighlightBrush { get; set; }

    /// <summary>ドラッグ終了時に確定した幅を通知する（設定へ保存する用）。</summary>
    public event EventHandler<double>? ResizeCompleted;

    private void OnManipulationStarted(object sender, ManipulationStartedRoutedEventArgs e)
    {
        _dragging = Target is not null;
        _startWidth = Target?.ActualWidth ?? 0;
    }

    private void OnManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e)
    {
        if (!_dragging || Target is null)
        {
            return;
        }

        // 対象は右側の列なので、左へドラッグすると幅が増える。
        var width = Math.Clamp(_startWidth - e.Cumulative.Translation.X, MinTargetWidth, MaxTargetWidth);
        Target.Width = new GridLength(width);
    }

    private void OnManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e)
    {
        _dragging = false;
        Background = Idle;
        if (Target is not null)
        {
            ResizeCompleted?.Invoke(this, Target.ActualWidth);
        }
    }

    private void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        try
        {
            ProtectedCursor = InputSystemCursor.Create(InputSystemCursorShape.SizeWestEast);
        }
        catch (Exception)
        {
            // カーソル形状は装飾なので、失敗してもリサイズ自体は継続する。
        }

        if (HighlightBrush is not null)
        {
            Background = HighlightBrush;
        }
    }

    private void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            Background = Idle;
        }
    }
}
