using System;
using System.Collections.Generic;
using System.Linq;

using TheGame28.Shared;

namespace TheGame28.Server;

public sealed class Game
{
    private readonly Player[] _players;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _turnDuration;
    private int _currentSeat;
    private long _battleStartedAt;
    private bool _skipBattle;

    public Game(IEnumerable<string> playerNames, Random? random = null, TimeProvider? clock = null,
        TimeSpan? turnDuration = null)
    {
        var names = playerNames.ToArray();
        if (names.Length != 4 || names.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("需要四个有效的玩家名称。", nameof(playerNames));

        (random ?? Random.Shared).Shuffle(names);
        float[] startingMoney = [10f, 14f, 16f, 18f];
        _players = [.. names.Select((name, i) => new Player((char)('A' + i), name, startingMoney[i]))];
        _clock = clock ?? TimeProvider.System;
        _turnDuration = turnDuration ?? TimeSpan.FromSeconds(45);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(_turnDuration, TimeSpan.Zero, nameof(turnDuration));
    }

    private int Round { get; set; } = 1;
    internal int Turn { get; private set; } = 1;
    internal int StrengthPotionsPurchased { get; set; }
    private TurnPhase Phase { get; set; } = TurnPhase.Preparation;
    private Player? Winner { get; set; }
    public TimeSpan? RemainingTime => Phase switch
    {
        TurnPhase.Battle => _turnDuration - _clock.GetElapsedTime(_battleStartedAt),
        TurnPhase.Finished => TimeSpan.Zero,
        _ => null
    };
    private int Income => (int)Math.Min(8L + 2L * Turn, 38L);

    private Player Current => _players[_currentSeat];

    public GameSnapshot GetSnapshot() => new(
        Round: Round,
        Turn: Turn,
        CurrentSeat: Current.Seat,
        Phase: Phase,
        RemainingSeconds: RemainingTime is { } time ? Math.Max(0d, Math.Ceiling(time.TotalSeconds)) : null,
        Income: Income,
        Winner: Winner?.GetCard(),
        Players: _players.Select(player => player.GetCard()).ToArray(),
        ShopOffers: Phase == TurnPhase.Shop ? Shop.GetOffers(this, Current) : [],
        UsableItems: Phase is TurnPhase.Preparation or TurnPhase.Shop ? Current.GetUsableItems(Phase) : []);

    public ActionResult Execute(GameCommand command) => command switch
    {
        GameCommand.NextPhase => AdvancePhase(),
        GameCommand.EndTurn => EndTurn(),
        GameCommand.Buy buy => Buy(buy.Code, buy.Quantity, buy.Target),
        GameCommand.Use use => Use(use.Code),
        GameCommand.Fight fight => Fight(fight.Action, fight.Target),
        _ => new(false, "未知的游戏命令。")
    };

    public string? ExpireTurn() => Phase == TurnPhase.Battle && RemainingTime <= TimeSpan.Zero
        ? FinishTurn($"{Current.Seat} 的回合超时。", timedOut: true)
        : null;

    private ActionResult AdvancePhase()
    {
        if (ActionError() is { } error)
            return new(false, error);

        if (Phase == TurnPhase.Preparation)
        {
            Phase = TurnPhase.Shop;
            return new(true, SettleInvestment() ?? "进入商店阶段。");
        }

        if (Phase == TurnPhase.Shop)
        {
            if (_skipBattle)
                return new(true, FinishTurn("投资结算回合，跳过战斗。"));

            Phase = TurnPhase.Battle;
            _battleStartedAt = _clock.GetTimestamp();
            return new(true, "进入战斗阶段。");
        }

        return new(false, "战斗阶段请选择一项行动，或结束回合。");
    }

    private ActionResult EndTurn()
    {
        if (ActionError() is { } error)
            return new(false, error);

        return new(true, FinishTurn($"{Current.Seat} 主动结束回合。"));
    }

    private ActionResult Buy(string productCode, float quantity, char? target)
    {
        if (ActionError(TurnPhase.Shop) is { } error)
            return new(false, error);

        return Shop.Buy(this, Current, productCode, quantity, target);
    }

    private ActionResult Use(string itemCode)
    {
        if (ActionError() is { } error)
            return new(false, error);

        return Current.TryUse(itemCode, Phase, Turn);
    }

    private ActionResult Fight(BattleAction action, char? targetSeat)
    {
        if (ActionError(TurnPhase.Battle) is { } error)
            return new(false, error);

        var player = Current;
        string message;
        switch (action)
        {
            case BattleAction.Income:
                player.Money += Income;
                message = $"{player.Seat} 获得 {Income} 金币。";
                break;
            case BattleAction.Heal:
                player.Health += player.Recovery;
                message = $"{player.Seat} 回复了血量。";
                break;
            case BattleAction.IncreaseAttack:
                player.Attack += 2f;
                message = $"{player.Seat} 强化了攻击。";
                break;
            case BattleAction.IncreaseCounterattack:
                player.Counterattack += 1.5f;
                player.CounterattackRatio += 0.002f;
                message = $"{player.Seat} 强化了反击。";
                break;
            case BattleAction.Attack:
                if (FindOpponent(targetSeat) is not { } target)
                    return new(false, "请选择一名仍存活的其他玩家。");
                message = ResolveAttack(player, target);
                break;
            default:
                return new(false, "未知的战斗行动。");
        }

        if (Phase == TurnPhase.Finished)
        {
            player.StrengthActive = false;
            return new(true, message);
        }

        return new(true, FinishTurn(message));
    }

    internal Player? FindAdjacentOpponent(char? seat)
    {
        var target = FindOpponent(seat);
        if (target is null)
            return null;

        var clockwise = NextLivingSeat(_currentSeat, -1);
        var counterclockwise = NextLivingSeat(_currentSeat, 1);
        return target == _players[clockwise] || target == _players[counterclockwise] ? target : null;
    }

    private Player? FindOpponent(char? seat) =>
        _players.FirstOrDefault(player => player.Seat == seat && player != Current && player.IsAlive);

    private string? ActionError(TurnPhase? requiredPhase = null)
    {
        if (Phase == TurnPhase.Finished)
            return "对局已结束。";
        if (ExpireTurn() is { } timeout)
            return timeout;
        return requiredPhase is null || Phase == requiredPhase ? null : "当前阶段无法执行该行动。";
    }

    private string? SettleInvestment()
    {
        if (!Current.IsInvesting)
            return null;

        Current.IsInvesting = false;
        Current.Money *= 3f;
        _skipBattle = true;
        return $"{Current.Seat} 的投资已结算，本回合跳过战斗。";
    }

    private string FinishTurn(string message, bool timedOut = false)
    {
        List<string> events = [message];
        if (Phase == TurnPhase.Preparation && SettleInvestment() is { } investment)
            events.Add(investment);

        if (timedOut)
        {
            Current.Money += Income;
            events.Add($"{Current.Seat} 默认获得 {Income} 金币。");
        }

        Current.StrengthActive = false;
        do
        {
            var nextSeat = NextLivingSeat(_currentSeat, 1);
            if (nextSeat <= _currentSeat)
                Round++;

            _currentSeat = nextSeat;
            Turn++;
            PrepareTurn(events);
        } while (Phase != TurnPhase.Finished && !Current.IsAlive);

        return string.Join(' ', events);
    }

    private int NextLivingSeat(int seat, int direction)
    {
        do
        {
            seat = (seat + direction + _players.Length) % _players.Length;
        } while (!_players[seat].IsAlive);

        return seat;
    }

    private void PrepareTurn(List<string> events)
    {
        Phase = TurnPhase.Preparation;
        _skipBattle = false;
        var player = Current;
        player.TickRegeneration();

        if (player.DetonatorDamage is { } damage)
        {
            player.DetonatorDamage = null;
            player.Shield = null;
            player.Health = Math.Max(0f, player.Health - damage);
            events.Add($"{player.Seat} 的引爆器到期，护盾消失。");
            if (!player.IsAlive)
                Eliminate(player, killer: null, events);
        }

    }

    private string ResolveAttack(Player source, Player target)
    {
        List<string> events = [$"{source.Seat} 攻击 {target.Seat}。"];
        var rawDamage = source.Attack * (source.StrengthActive ? 1.33f : 1f);
        var damage = rawDamage;
        var shieldTriggered = false;

        if (target.Shield is { IsActive: true } shield)
        {
            shieldTriggered = true;
            damage *= 1f - shield.Absorption;
            target.Money += shield.Refund;
            target.Shield = null;
            target.DetonatorDamage = null;
            events.Add($"{target.Seat} 的护盾抵消了伤害。");
        }

        target.Health = Math.Max(0f, target.Health - damage);
        if (!target.IsAlive)
            Eliminate(target, source, events);

        if (shieldTriggered || target.IsAlive)
        {
            var ratio = target.CounterattackRatio + (shieldTriggered ? 0.20f : 0f);
            var counterDamage = target.Counterattack + rawDamage * ratio;
            events.Add(shieldTriggered
                ? $"{target.Seat} 的护盾反击 {source.Seat}。"
                : $"{target.Seat} 反击 {source.Seat}。");
            source.Health = Math.Max(0f, source.Health - counterDamage);
            if (!source.IsAlive)
                Eliminate(source, target.IsAlive ? target : null, events);
        }

        return string.Join(' ', events);
    }

    private void Eliminate(Player victim, Player? killer, List<string> events)
    {
        events.Add($"{victim.Seat} 出局。");
        if (killer is not null)
        {
            victim.TransferLootTo(killer);
            events.Add($"{killer.Seat} 获得击杀奖励。");
        }

        victim.ClearOnEliminated();

        var survivors = _players.Where(player => player.IsAlive).ToArray();
        if (survivors.Length <= 1)
        {
            Winner = survivors.Length == 1 ? survivors[0] : null;
            Phase = TurnPhase.Finished;
        }
    }
}
