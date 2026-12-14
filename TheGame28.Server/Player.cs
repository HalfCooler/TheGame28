using System;
using System.Collections.Generic;

using TheGame28.Shared;

namespace TheGame28.Server;

internal sealed class Player(char seat, string name, float startingMoney)
{
    public char Seat { get; } = seat;
    public string Name { get; } = name;
    public float Health { get; set; } = 20f;
    public float Attack { get; set; } = 2f;
    public float Recovery { get; set; } = 2f;
    public float Counterattack { get; set; } = 2f;
    public float CounterattackRatio { get; set; } = 0.085f;
    public float Money { get; set; } = startingMoney;
    public bool IsAlive => Health > 0f;

    public bool HasInvested { get; set; }
    public bool IsInvesting { get; set; }
    public int ShieldsPurchased { get; set; }
    public Shield? Shield { get; set; }
    public int? DetonatorDamage { get; set; }
    public int StrengthPotions { get; set; }
    public int RegenerationPotions { get; set; }
    public bool StrengthActive { get; set; }
    public List<RegenerationEffect> Regeneration { get; } = [];

    public PlayerCard GetCard()
    {
        var health = Health;
        int? shortestRegeneration = null;
        foreach (var effect in Regeneration)
        {
            health *= 1f + effect.Bonus;
            if (shortestRegeneration is null || effect.TurnsRemaining < shortestRegeneration)
                shortestRegeneration = effect.TurnsRemaining;
        }

        return new(Seat, Name, health, Money, IsAlive, shortestRegeneration);
    }

    public IReadOnlyList<UsableItemOffer> GetUsableItems(TurnPhase phase)
    {
        List<UsableItemOffer> items = [];
        if (phase == TurnPhase.Preparation)
        {
            if (StrengthPotions > 0 && !StrengthActive)
                items.Add(new("strength", "力量药水", StrengthPotions));
            if (RegenerationPotions > 0)
                items.Add(new("regen", "再生药水", RegenerationPotions));
        }
        else if (phase == TurnPhase.Shop && Shield is { IsActive: false })
        {
            items.Add(new("shield", "护盾", null));
        }

        return items;
    }

    public ActionResult TryUse(string itemCode, TurnPhase phase, int turn)
    {
        switch (itemCode.ToLowerInvariant())
        {
            case "shield":
                if (phase != TurnPhase.Shop)
                    return new(false, "当前阶段无法执行该行动。");
                if (Shield is not { IsActive: false } shield)
                    return new(false, "当前无法使用该物品。");
                Shield = shield with { IsActive = true };
                return new(true, $"{Seat} 使用了护盾。");

            case "strength":
                if (phase != TurnPhase.Preparation)
                    return new(false, "当前阶段无法执行该行动。");
                if (StrengthPotions <= 0 || StrengthActive)
                    return new(false, "当前无法使用该物品。");
                StrengthPotions--;
                StrengthActive = true;
                return new(true, $"{Seat} 使用了力量药水。");

            case "regen":
                if (phase != TurnPhase.Preparation)
                    return new(false, "当前阶段无法执行该行动。");
                if (RegenerationPotions <= 0)
                    return new(false, "当前无法使用该物品。");
                RegenerationPotions--;
                Regeneration.Add(new(0.20f + 0.002f * turn));
                return new(true, $"{Seat} 使用了再生药水。");

            default:
                return new(false, "未知的物品。");
        }
    }

    public void TickRegeneration()
    {
        foreach (var effect in Regeneration)
            effect.TurnsRemaining--;
        Regeneration.RemoveAll(effect => effect.TurnsRemaining == 0);
    }

    public string StealFrom(Player target)
    {
        if (target.DetonatorDamage is not null)
        {
            target.DetonatorDamage = null;
            var retaliation = 0.25f * target.Health * target.Attack;
            Health -= Math.Min(retaliation, Math.Max(0f, Health - 1f));
            return $"{Seat} 对 {target.Seat} 的探囊取物触发了引爆器，偷取失败。";
        }

        var health = 0.03f * target.Health;
        var attack = 0.02f * target.Attack;
        var money = 0.01f * target.Money;
        target.Health -= health;
        target.Attack -= attack;
        target.Money -= money;
        Health += health;
        Attack += attack;
        Money += money;

        StrengthPotions += target.StrengthPotions;
        RegenerationPotions += target.RegenerationPotions;
        Regeneration.AddRange(target.Regeneration);
        target.StrengthPotions = 0;
        target.RegenerationPotions = 0;
        target.Regeneration.Clear();
        if (Shield is null && target.Shield is { } shield)
        {
            Shield = shield;
            target.Shield = null;
        }

        return $"{Seat} 对 {target.Seat} 使用了探囊取物。";
    }

    public void TransferLootTo(Player killer)
    {
        killer.Money += GetCard().Money * (IsInvesting ? 0.05f : 0.5f);
        killer.StrengthPotions += StrengthPotions;
        killer.RegenerationPotions += RegenerationPotions;
        if (killer.Shield is null && Shield is { IsActive: false } shield)
            killer.Shield = shield;
    }

    public void ClearOnEliminated()
    {
        Money = 0f;
        IsInvesting = false;
        Shield = null;
        DetonatorDamage = null;
        StrengthPotions = 0;
        RegenerationPotions = 0;
        StrengthActive = false;
        Regeneration.Clear();
    }
}

internal sealed record Shield(int PurchaseIndex, bool IsActive = false)
{
    public float Absorption => Math.Max(0.5f, 1f - 0.1f * PurchaseIndex);
    public float Refund => Math.Min(25f, 5f * PurchaseIndex);
}

internal sealed class RegenerationEffect(float bonus)
{
    public float Bonus { get; } = bonus;
    public int TurnsRemaining { get; set; } = 2;
}
