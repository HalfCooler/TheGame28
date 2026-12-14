using System;
using System.Globalization;
using System.Linq;
using System.Text;

using TheGame28.Server;
using TheGame28.Shared;
using SystemConsole = System.Console;

namespace TheGame28.Client.Console;

internal static class Program
{
    private static void Main()
    {
        SystemConsole.OutputEncoding = Encoding.UTF8;
        var game = new Game(["玩家 1", "玩家 2", "玩家 3", "玩家 4"]);
        var input = new ConsoleInput();
        SystemConsole.WriteLine("二八杀 TheGame28 | look 查看当前阶段 | quit 退出");

        var snapshot = game.GetSnapshot();
        ShowTurn(snapshot);

        while (snapshot.Phase != TurnPhase.Finished)
        {
            SystemConsole.Write($"{snapshot.CurrentSeat}> ");
            var read = input.ReadLine(() => game.RemainingTime);

            if (game.ExpireTurn() is { } timeout)
            {
                SystemConsole.WriteLine(timeout);
            }
            else if (read.EndOfInput)
            {
                return;
            }
            else if (read.TimedOut || string.IsNullOrWhiteSpace(read.Line))
            {
                continue;
            }
            else if (read.Line.Trim().Equals("quit", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }
            else if (read.Line.Trim().Equals("look", StringComparison.OrdinalIgnoreCase))
            {
                ShowTurn(game.GetSnapshot());
                continue;
            }
            else
            {
                var (command, error) = ParseCommand(snapshot, read.Line);
                SystemConsole.WriteLine(command is null ? error : game.Execute(command).Message);
            }

            var next = game.GetSnapshot();
            if (next.Phase != TurnPhase.Finished && (next.Turn != snapshot.Turn || next.Phase != snapshot.Phase))
                ShowTurn(next);
            snapshot = next;
        }

        if (snapshot.Winner is { } winner)
            SystemConsole.WriteLine($"{winner.Seat} 席的{winner.Name}获胜！");
        else
            SystemConsole.WriteLine("本局无胜者。");
    }

    private static (GameCommand? Command, string? Error) ParseCommand(GameSnapshot snapshot, string line)
    {
        var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1)
        {
            return parts[0].ToLowerInvariant() switch
            {
                "next" => (new GameCommand.NextPhase(), null),
                "end" => (new GameCommand.EndTurn(), null),
                "gold" => (new GameCommand.Fight(BattleAction.Income), null),
                "heal" => (new GameCommand.Fight(BattleAction.Heal), null),
                "train" => (new GameCommand.Fight(BattleAction.IncreaseAttack), null),
                "counter" => (new GameCommand.Fight(BattleAction.IncreaseCounterattack), null),
                _ => (null, "无法识别命令。输入 look 查看可用命令。")
            };
        }

        return parts[0].ToLowerInvariant() switch
        {
            "attack" when parts.Length == 2 && ParseSeat(parts[1]) is { } target =>
                (new GameCommand.Fight(BattleAction.Attack, target), null),
            "use" when parts.Length == 2 => (new GameCommand.Use(parts[1]), null),
            "buy" when parts.Length is 2 or 3 => ParseBuy(snapshot, parts),
            _ => (null, "命令格式无效。输入 look 查看可用命令。")
        };
    }

    private static (GameCommand? Command, string? Error) ParseBuy(GameSnapshot snapshot, string[] parts)
    {
        var code = parts[1];
        var offer = snapshot.ShopOffers.FirstOrDefault(o => o.Code.Equals(code, StringComparison.OrdinalIgnoreCase));
        if (offer is null)
            return (new GameCommand.Buy(code), null);

        return offer.ArgKind switch
        {
            ShopArgKind.Target => parts.Length == 3 && ParseSeat(parts[2]) is { } victim
                ? (new GameCommand.Buy(offer.Code, Target: victim), null)
                : (null, $"用法：buy {offer.Code} <座位 A-D>。"),
            ShopArgKind.Quantity when parts.Length == 3 => float.TryParse(parts[2], out var qty)
                ? (new GameCommand.Buy(offer.Code, qty), null)
                : (null, "仅属性商品接受数量，数量可用小数。"),
            _ when parts.Length == 2 => (new GameCommand.Buy(offer.Code), null),
            _ => (null, "仅属性商品接受数量，数量可用小数。")
        };
    }

    private static char? ParseSeat(string text) => text.Length == 1 && char.ToUpperInvariant(text[0]) is >= 'A' and <= 'D'
        ? char.ToUpperInvariant(text[0])
        : null;

    private static void ShowTurn(GameSnapshot snapshot)
    {
        var phase = snapshot.Phase switch
        {
            TurnPhase.Preparation => "准备",
            TurnPhase.Shop => "商店",
            _ => "战斗"
        };
        var timing = snapshot.RemainingSeconds is { } seconds ? $"剩余 {seconds} 秒" : "不限时";
        SystemConsole.WriteLine($"\n第 {snapshot.Round} 轮 · 第 {snapshot.Turn} 回合 · {snapshot.CurrentSeat} · {phase}阶段（{timing}）");

        foreach (var card in snapshot.Players)
        {
            if (!card.IsAlive)
            {
                SystemConsole.WriteLine($"  {card.Seat} {card.Name}  已出局");
                continue;
            }

            var regeneration = card.RegenerationTurns is { } turns ? $"  再生剩余 {turns} 回合" : "";
            SystemConsole.WriteLine($"  {card.Seat} {card.Name}  血量 {Format(card.Health)}  金币 {Format(card.Money)}{regeneration}");
        }

        switch (snapshot.Phase)
        {
            case TurnPhase.Preparation:
                ShowPreparation(snapshot);
                break;
            case TurnPhase.Shop:
                ShowShop(snapshot);
                break;
            case TurnPhase.Battle:
                SystemConsole.WriteLine($"  heal 回血 | train 攻击 +2 | attack <座位> 攻击 | counter 反击 +1.5 (+0.2%) | gold 加 {snapshot.Income} 金币");
                break;
        }

        SystemConsole.WriteLine("  end 结束回合");
    }

    private static void ShowPreparation(GameSnapshot snapshot)
    {
        if (snapshot.UsableItems.Count == 0)
        {
            SystemConsole.WriteLine("  当前没有可饮用的药水。");
        }
        else
        {
            foreach (var item in snapshot.UsableItems)
                SystemConsole.WriteLine($"  use {item.Code,-8}  饮用{item.Name}（持有 {item.Count}）");
        }

        SystemConsole.WriteLine("  next  结算投资并进入商店");
    }

    private static void ShowShop(GameSnapshot snapshot)
    {
        foreach (var offer in snapshot.ShopOffers)
        {
            var suffix = offer.ArgKind switch
            {
                ShopArgKind.Target => " <座位>",
                ShopArgKind.Quantity => " [数量]",
                _ => ""
            };
            var unit = offer.ArgKind == ShopArgKind.Quantity ? "/点" : "";
            SystemConsole.WriteLine($"  buy {offer.Code}{suffix}  {offer.Name} {Format(offer.UnitPrice)}{unit} 金币 {offer.DisabledReason}".TrimEnd());
        }

        foreach (var item in snapshot.UsableItems)
            SystemConsole.WriteLine($"  use {item.Code}  激活{item.Name}");

        SystemConsole.WriteLine("  next  结束购物并结算当前阶段");
    }

    private static string Format(float number) =>
        number is > 0f and < 0.01f ? "<0.01" : number.ToString("0.##", CultureInfo.InvariantCulture);
}
