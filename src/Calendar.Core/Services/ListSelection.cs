namespace Calendar.Core.Services;

/// <summary>選択欄（プルダウン）と編集中の値のやり取り。</summary>
public static class ListSelection
{
    /// <summary>
    /// 選択欄から書き戻された位置を、今の位置に反映した結果を返す。
    /// 選択欄は候補が差し替わると選択なし（負の値）を書き戻すが、利用者が選んだものではないので今の位置を保つ。
    /// </summary>
    public static int Accept(int current, int written) => written < 0 ? current : written;
}
