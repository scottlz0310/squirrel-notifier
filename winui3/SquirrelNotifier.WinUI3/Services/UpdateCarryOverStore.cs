// <copyright file="UpdateCarryOverStore.cs" company="PlaceholderCompany">
// Copyright (c) PlaceholderCompany. All rights reserved.
// </copyright>

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SquirrelNotifier.WinUI3.Models;

namespace SquirrelNotifier.WinUI3.Services;

/// <summary>
/// 更新の再起動をまたいで、保留中のレビューイベントを引き継ぐ（#569）。
/// 保留はメモリだけにあり、受信済みのイベントは再起動後に配送されないため、保存しないと失われる.
/// </summary>
/// <param name="directory">設定ディレクトリ.</param>
internal sealed class UpdateCarryOverStore(string directory)
{
    private readonly string _path = Path.Combine(directory, "update-carryover.json");

    // 削除できなかった引き継ぎを、次の起動で処理しないための記録。破棄した内容のハッシュを持つ
    private readonly string _discardedPath = Path.Combine(directory, "update-carryover.discarded");
    private string? _savedHash;

    public void Save(IReadOnlyList<ReviewEvent> events)
    {
        ArgumentNullException.ThrowIfNull(events);
        if (events.Count == 0)
        {
            Delete();
            return;
        }

        Directory.CreateDirectory(directory);
        string temporaryPath = _path + ".tmp";
        string content = JsonSerializer.Serialize(
            events.Select(reviewEvent => new CarriedReviewEvent(reviewEvent, reviewEvent.ReceivedTime)));
        File.WriteAllText(temporaryPath, content);
        File.Move(temporaryPath, _path, overwrite: true);
        _savedHash = Hash(content);
        File.Delete(_discardedPath);
    }

    /// <summary>保存したイベントを読み、ファイルを削除する.</summary>
    /// <returns>保存した順のイベント。保存が無い場合と、破棄した内容の場合は空.</returns>
    public IReadOnlyList<ReviewEvent> Take()
    {
        if (!File.Exists(_path))
        {
            return [];
        }

        string content = File.ReadAllText(_path);

        bool isDiscarded = File.Exists(_discardedPath) && File.ReadAllText(_discardedPath) == Hash(content);

        // 読めない内容でも削除する。残すと起動のたびに同じ失敗を繰り返す
        Delete();
        File.Delete(_discardedPath);
        if (isDiscarded)
        {
            return [];
        }

        List<CarriedReviewEvent> carried = JsonSerializer.Deserialize<List<CarriedReviewEvent>>(content) ?? [];
        foreach (CarriedReviewEvent item in carried)
        {
            item.Event.ReceivedTime = item.ReceivedTime;
        }

        return [.. carried.Select(item => item.Event)];
    }

    public void Delete() => File.Delete(_path);

    /// <summary>
    /// 保存した引き継ぎを使わないことにして削除する。削除できない場合は、次の起動で処理しないように
    /// 記録したうえで、削除の失敗を呼び出し元へ伝える.
    /// </summary>
    public void Discard()
    {
        try
        {
            Delete();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (_savedHash is not null)
            {
                File.WriteAllText(_discardedPath, _savedHash);
            }

            throw;
        }
    }

    private static string Hash(string content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    // ReceivedTime は ReviewEvent の JSON に含まれないため、並べて保存する
    private sealed record CarriedReviewEvent(ReviewEvent Event, DateTime ReceivedTime);
}
