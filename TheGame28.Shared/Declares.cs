using System.Collections.Generic;

namespace TheGame28.Shared;

public enum TurnPhase { Preparation, Shop, Battle, Finished }
public enum ShopArgKind { None, Quantity, Target }
public enum BattleAction { Income, Heal, IncreaseAttack, Attack, IncreaseCounterattack }
public readonly record struct PlayerCard(char Seat, string Name, float Health, float Money, bool IsAlive, int? RegenerationTurns);
public sealed record ShopOffer(string Code, string Name, float UnitPrice, ShopArgKind ArgKind, string? DisabledReason);
public sealed record UsableItemOffer(string Code, string Name, int? Count);
public readonly record struct ActionResult(bool Accepted, string Message);

public sealed record GameSnapshot(
    int Round,
    int Turn,
    char CurrentSeat,
    TurnPhase Phase,
    double? RemainingSeconds,
    int Income,
    PlayerCard? Winner,
    IReadOnlyList<PlayerCard> Players,
    IReadOnlyList<ShopOffer> ShopOffers,
    IReadOnlyList<UsableItemOffer> UsableItems);

public abstract record GameCommand
{
    public sealed record NextPhase : GameCommand;
    public sealed record EndTurn : GameCommand;
    public sealed record Buy(string Code, float Quantity = 1f, char? Target = null) : GameCommand;
    public sealed record Use(string Code) : GameCommand;
    public sealed record Fight(BattleAction Action, char? Target = null) : GameCommand;
}
