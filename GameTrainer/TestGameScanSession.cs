using System.Globalization;
using System.IO.Pipes;
using static GameTrainer.TestGameFields;

namespace GameTrainer;

internal sealed class TestGameScanSession(TestGameFields source, Func<bool> isCurrentTarget, Action<string>? feedback = null)
{
    private Field[] candidates = [];
    private bool narrowedToCoins;
    private CoinLocation? locatedCoins;
    private (int Expected, int Desired, Guid? Publication)? pendingWrite;
    private (NamedPipeClientStream Connection, int Value)? freeze;

    internal int? FrozenValue => freeze?.Value;
    internal IReadOnlyList<Field> Candidates => candidates;
    internal int? ConfirmedCoins => locatedCoins?.Value ?? (narrowedToCoins ? candidates[0].Value : null);
    internal bool CanModify => ConfirmedCoins.HasValue && freeze is null;
    internal bool CanFreeze => narrowedToCoins && freeze is null;
    internal (int Expected, int Desired)? PendingPreview => pendingWrite is { } write ? (write.Expected, write.Desired) : null;
    internal int? Readback { get; private set; }

    internal void Clear()
    {
        ClearSearch();
        Report("已清除搜尋與待確認修改。");
    }

    internal void Handle(string verb, string input)
    {
        switch (verb)
        {
            case "scan":
            case "next":
                Search(input, next: verb == "next");
                break;
            case "set":
                PrepareWrite(input);
                break;
            case "locate":
                LocateCoins(input);
                break;
            case "freeze":
                StartFreeze(input);
                break;
            case "stop" when input.Length == 0:
                if (!StopFreeze())
                {
                    Report("目前沒有金幣鎖定。");
                }
                break;
            case "confirm" when input.Length == 0:
                ConfirmWrite();
                break;
            case "cancel" when input.Length == 0:
                pendingWrite = null;
                Report("已取消待確認的修改。");
                break;
            default:
                Report("請單獨輸入 confirm、cancel 或 stop。");
                break;
        }
    }

    private void Search(string input, bool next)
    {
        Fields fields = next ? candidates.Aggregate((Fields)0, (keys, field) => keys | field.Key) : Fields.All;
        ClearSearch();
        if (!TryParseValue(input, out int value))
        {
            Report("搜尋值無效。請輸入 Int32 範圍內的十進位整數（-2147483648 至 2147483647）。");
            return;
        }
        if (fields == 0)
        {
            Report("沒有有效候選。請先使用 scan 重新初搜。", "沒有有效候選。請先執行初次搜尋。");
            return;
        }

        Field[] snapshot;
        try
        {
            snapshot = source.ReadAsync(fields).GetAwaiter().GetResult();
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Report("無法讀取搜尋欄位。請重新整理並確認已選取同次建置的 TestGame。");
            return;
        }
        if (!isCurrentTarget())
        {
            Report("搜尋期間 TestGame 已失效。請重新整理並選取目標。");
            return;
        }

        candidates = snapshot.Where(field => field.Value == value).ToArray();
        string label = next ? "下一次搜尋" : "第一次搜尋";
        Report($"{label} {value}：{candidates.Length} 筆符合。");
        foreach (Field field in candidates)
        {
            Report($"  {field.Id} | {field.Name} | 值 {field.Value}");
        }
        if (!next)
        {
            return;
        }

        narrowedToCoins = candidates is [{ Key: Fields.Coins }];
        (string commandMessage, string visualMessage) = candidates.Length switch
        {
            0 => ("沒有符合的候選。請使用 scan 重新初搜。", "沒有符合的候選。請重新初搜。"),
            1 when narrowedToCoins => ("已確認唯一候選為 TestGame 的金幣欄位。輸入 set <Int32> 準備修改。", "已確認唯一候選為金幣。"),
            1 => ("唯一候選不是 TestGame 的金幣欄位。請使用 scan 重新初搜。", "唯一候選為干擾欄位。請重新初搜。"),
            _ => ("候選仍有多筆。請改變 TestGame 的值後再執行 next。", "候選仍有多筆。請改變 TestGame 的值後再執行次搜。"),
        };
        Report(commandMessage, visualMessage);
    }

    private void LocateCoins(string input)
    {
        ClearSearch();
        if (input.Length == 0)
        {
            Report("重新定位失敗。請輸入欄位識別碼，例如 locate coins。");
            return;
        }

        try
        {
            if (source.LocateAsync(input).GetAwaiter().GetResult() is not { } location)
            {
                Report("重新定位失敗。TestGame 未公開此欄位，請確認識別碼後重試。");
                return;
            }
            if (!isCurrentTarget())
            {
                Report("重新定位失敗。目標已失效，請重新選取 TestGame。");
                return;
            }

            locatedCoins = location;
            Report($"重新定位成功: coins | 金幣 | 值 {location.Value}。輸入 set <Int32> 準備修改。", $"已重新定位金幣，當前值為 {location.Value}。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Report("重新定位失敗。請重新整理並確認已選取同次建置的 TestGame。");
        }
    }

    private void PrepareWrite(string input)
    {
        pendingWrite = null;
        if (freeze is not null)
        {
            Report("金幣鎖定中。請先輸入 stop。", "金幣鎖定中。請先停止鎖定。");
            return;
        }
        if (!TryParseValue(input, out int desired))
        {
            Report("修改值無效。請輸入 Int32 範圍內的十進位整數。");
            return;
        }
        if (!narrowedToCoins && locatedCoins is null)
        {
            Report("請先使用 next 確認唯一的金幣欄位，或使用 locate coins 重新定位。", "請先透過次搜確認金幣，或使用重新定位。");
            return;
        }

        int expected = locatedCoins?.Value ?? candidates[0].Value;
        pendingWrite = (expected, desired, locatedCoins?.Publication);
        Report($"待確認金幣修改: {expected} -> {desired}。輸入 confirm 確認，或 cancel 取消。", $"請確認金幣由 {expected} 改為 {desired}。");
    }

    private void ConfirmWrite()
    {
        if (pendingWrite is not { } write)
        {
            Report("沒有待確認的金幣修改。");
            return;
        }

        ClearSearch();
        if (!isCurrentTarget())
        {
            Report("目標已失效。請重新選取 TestGame 並初搜。");
            return;
        }

        try
        {
            (WriteStatus status, int actual) =
                source.WriteCoinsAsync(write.Expected, write.Desired, write.Publication).GetAwaiter().GetResult();
            if (status == WriteStatus.Changed && actual == write.Desired)
            {
                Readback = actual;
                Report($"金幣修改完成: {write.Expected} -> {write.Desired}，回讀: {actual}。");
            }
            else if (status == WriteStatus.Stale)
            {
                Report($"金幣已變為 {actual}。請使用 scan 重新初搜。", $"金幣已變為 {actual}。請重新搜尋或定位。");
            }
            else if (status == WriteStatus.Frozen)
            {
                Report("金幣鎖定中。停止鎖定後請使用 scan 重新初搜。", "金幣鎖定中。停止鎖定後請重新初搜。");
            }
            else if (status == WriteStatus.Unavailable)
            {
                Report("重新定位失敗。金幣欄位已失效，請使用 locate coins 重新確認。", "金幣欄位已失效。請重新定位。");
            }
            else
            {
                Report($"回讀值 {actual} 與預期 {write.Desired} 不符。請使用 scan 重新初搜。",
                    $"回讀值 {actual} 與預期 {write.Desired} 不符。請重新搜尋或定位。");
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Report("未能取得修改回讀結果。請使用 scan 確認目前值。", "未能取得修改回讀結果。請重新搜尋以確認目前值。");
        }
    }

    private void StartFreeze(string input)
    {
        if (freeze is { } current)
        {
            Report($"金幣已鎖定為 {current.Value}。輸入 stop 可解除。", $"金幣已鎖定為 {current.Value}。");
            return;
        }
        if (!TryParseValue(input, out int desired))
        {
            Report("鎖定值無效。請輸入 Int32 範圍內的十進位整數。");
            return;
        }
        if (!narrowedToCoins)
        {
            Report("請先使用 next 將候選縮小到唯一的金幣欄位。", "請先透過次搜確認唯一的金幣欄位。");
            return;
        }
        if (!isCurrentTarget())
        {
            ClearSearch();
            Report("目標已失效。請重新選取 TestGame 並初搜。");
            return;
        }

        pendingWrite = null;
        try
        {
            (WriteStatus status, int actual, NamedPipeClientStream? connection) =
                source.StartFreezeAsync(candidates[0].Value, desired).GetAwaiter().GetResult();
            if (connection is not null)
            {
                freeze = (connection, actual);
                candidates[0] = candidates[0] with { Value = actual };
                Report($"金幣鎖定已啟用: {actual}。");
                return;
            }

            ClearSearch();
            Report(status == WriteStatus.Stale
                ? $"金幣已變為 {actual}。請使用 scan 重新初搜。"
                : $"未能確認鎖定值。TestGame 回報 {actual}，請使用 scan 重新初搜。");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            Report("未能啟用鎖定。請確認 TestGame 正在執行且未被另一個工作階段鎖定。");
        }
    }

    internal bool StopFreeze()
    {
        if (freeze is not { } current)
        {
            return false;
        }
        freeze = null;
        using (current.Connection)
        {
            try
            {
                if (isCurrentTarget())
                {
                    TestGameFields.StopFreezeAsync(current.Connection).GetAwaiter().GetResult();
                }
                Report("金幣鎖定已停止。");
            }
            catch (Exception error) when (error is IOException or InvalidOperationException or UnauthorizedAccessException or OperationCanceledException)
            {
                Report("鎖定連線已關閉，未取得 TestGame 的停止回覆。");
            }
        }
        return true;
    }

    private void ClearSearch()
    {
        candidates = [];
        Readback = null;
        narrowedToCoins = false;
        locatedCoins = null;
        pendingWrite = null;
    }

    private void Report(string message, string? visualMessage = null)
    {
        if (feedback is null)
        {
            Console.WriteLine(message);
        }
        else
        {
            feedback(visualMessage ?? message);
        }
    }

    private static bool TryParseValue(string value, out int parsed) =>
        int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed);
}
