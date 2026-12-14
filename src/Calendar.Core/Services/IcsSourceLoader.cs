using System.Text;
using Calendar.Core.Ics;
using Calendar.Core.Models;

namespace Calendar.Core.Services;

/// <summary>ファイル読み取り（リトライ付き）と解析を担当する。</summary>
public sealed class IcsSourceLoader
{
    private static readonly int[] RetryDelaysMs = { 100, 300, 900 };

    /// <summary>
    /// ICS ファイルを読み込んでスナップショットを作る。
    /// 内容が前回と同一なら null を返す（無駄な再解析・再描画を避ける。要求 7）。
    /// </summary>
    public async Task<SourceSnapshot?> LoadAsync(
        string sourceId,
        string path,
        ulong? previousHash,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        ArgumentNullException.ThrowIfNull(path);

        if (!File.Exists(path))
        {
            // ファイル未作成・削除済み: 空のスナップショットとして扱う（表示は空になるが例外にしない）。
            return SourceSnapshot.Empty(sourceId);
        }

        var text = await ReadAllTextWithRetryAsync(path, cancellationToken).ConfigureAwait(false);
        var hash = Fnv1a.Compute(text);
        if (previousHash.HasValue && previousHash.Value == hash)
        {
            return null;
        }

        var document = IcsParser.Parse(text, sourceId);
        foreach (var (tzId, offset) in document.TimeZoneOffsets)
        {
            TimeZoneFallbacks[tzId] = offset;
        }

        return SourceSnapshot.Build(sourceId, document.Events, hash, document.Warnings);
    }

    /// <summary>VTIMEZONE 由来のオフセット。TimeZoneResolver へ渡して解決不能 TZID の保険にする。</summary>
    public Dictionary<string, TimeSpan> TimeZoneFallbacks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Atomic Replace 中のロックに備え、指数バックオフで再試行する（要求 6）。
    /// </summary>
    public static async Task<string> ReadAllTextWithRetryAsync(
        string path, CancellationToken cancellationToken = default)
    {
        Exception? last = null;
        for (var attempt = 0; attempt <= RetryDelaysMs.Length; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete, 64 * 1024, useAsync: true);
                using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
                return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                if (attempt < RetryDelaysMs.Length)
                {
                    await Task.Delay(RetryDelaysMs[attempt], cancellationToken).ConfigureAwait(false);
                }
            }
        }

        throw new IcsParseException($"ファイルを読み取れませんでした: {path}", last!);
    }
}
