using System;
using System.Collections.Generic;
using System.Linq;

using TheGame28.Shared;

namespace TheGame28.Server;

internal abstract record ShopItem(string Code, string Name)
{
    public abstract ShopArgKind ArgKind { get; }
    public abstract float GetUnitPrice(Game game, Player player);
    public virtual string? GetRestriction(Player player) => null;
}

internal sealed record StatItem(
    string Code,
    string Name,
    float UnitPrice,
    Action<Player, float> Add) : ShopItem(Code, Name)
{
    public override ShopArgKind ArgKind => ShopArgKind.Quantity;
    public override float GetUnitPrice(Game game, Player player) => UnitPrice;
}

internal sealed record SingleItem(
    string Code,
    string Name,
    Func<Game, Player, float> PriceSelector,
    Action<Game, Player> Apply,
    Func<Player, string?>? RestrictionSelector = null) : ShopItem(Code, Name)
{
    public override ShopArgKind ArgKind => ShopArgKind.None;
    public override float GetUnitPrice(Game game, Player player) => PriceSelector(game, player);
    public override string? GetRestriction(Player player) => RestrictionSelector?.Invoke(player);
}

internal sealed record TargetedItem(
    string Code,
    string Name,
    Func<Game, Player, float> PriceSelector,
    Func<Game, char?, Player?> FindTarget,
    string InvalidTargetMessage,
    Func<Game, Player, Player, string> Apply) : ShopItem(Code, Name)
{
    public override ShopArgKind ArgKind => ShopArgKind.Target;
    public override float GetUnitPrice(Game game, Player player) => PriceSelector(game, player);
}

internal static class Shop
{
    private static readonly ShopItem[] Catalog =
    [
        new SingleItem(
            Code: "investment",
            Name: "投资",
            PriceSelector: (_, player) => player.Money / 2f,
            Apply: (_, player) =>
            {
                player.HasInvested = true;
                player.IsInvesting = true;
            },
            RestrictionSelector: player => player.HasInvested ? "每局只能投资一次。" : null),

        new SingleItem(
            Code: "shield",
            Name: "护盾",
            PriceSelector: (_, player) => 20f + 10f * player.ShieldsPurchased,
            Apply: (_, player) =>
            {
                player.Shield = new(player.ShieldsPurchased++);
            },
            RestrictionSelector: player => player.Shield is not null ? "最多同时持有一个护盾。" : null),

        new SingleItem(
            Code: "detonator",
            Name: "引爆器",
            PriceSelector: (_, player) => 8.5f * player.ShieldsPurchased,
            Apply: (_, player) => player.DetonatorDamage = player.ShieldsPurchased,
            RestrictionSelector: player => player.Shield is not { IsActive: true }
                ? "购买引爆器需要已生效的护盾。"
                : player.DetonatorDamage is not null ? "引爆器已经生效。" : null),

        new StatItem("health", "血量", 3f, (player, qty) => player.Health += qty),
        new StatItem("attack", "伤害", 15f, (player, qty) => player.Attack += qty),
        new StatItem("recovery", "回血", 15f, (player, qty) => player.Recovery += qty),
        new StatItem("counterattack", "反击", 30f, (player, qty) => player.Counterattack += qty),

        new SingleItem(
            Code: "strength",
            Name: "力量药水",
            PriceSelector: (game, _) => 40f + 10f * game.StrengthPotionsPurchased,
            Apply: (game, player) =>
            {
                player.StrengthPotions++;
                game.StrengthPotionsPurchased++;
            },
            RestrictionSelector: player => player.StrengthPotions >= 1 ? "最多持有 1 瓶力量药水。" : null),

        new SingleItem(
            Code: "regen",
            Name: "再生药水",
            PriceSelector: (game, _) => 20f + game.Turn,
            Apply: (_, player) => player.RegenerationPotions++),

        new TargetedItem(
            Code: "theft",
            Name: "探囊取物",
            PriceSelector: (_, _) => 15f,
            FindTarget: (game, seat) => game.FindAdjacentOpponent(seat),
            InvalidTargetMessage: "探囊取物只能选择相邻的存活玩家。",
            Apply: (_, player, target) => player.StealFrom(target))
    ];

    private static readonly Dictionary<string, ShopItem> ByCode =
        Catalog.ToDictionary(item => item.Code, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<ShopOffer> GetOffers(Game game, Player player) =>
        [.. Catalog.Select(item =>
        {
            var price = item.GetUnitPrice(game, player);
            var reason = item.GetRestriction(player);
            if (reason is null && item.ArgKind != ShopArgKind.Quantity && price > player.Money)
                reason = "金币不足";

            return new ShopOffer(item.Code, item.Name, price, item.ArgKind, reason);
        })];

    public static ActionResult Buy(Game game, Player player, string productCode, float quantity, char? targetSeat)
    {
        if (!ByCode.TryGetValue(productCode, out var item))
            return new(false, "未知的商品。");

        if (!float.IsFinite(quantity) || quantity <= 0f || (item.ArgKind != ShopArgKind.Quantity && quantity != 1f))
            return new(false, "数量必须为正。只有属性允许按数量购买。");

        if (item.GetRestriction(player) is { } restriction)
            return new(false, restriction);

        Player? target = null;
        if (item is TargetedItem targeted)
        {
            target = targeted.FindTarget(game, targetSeat);
            if (target is null)
                return new(false, targeted.InvalidTargetMessage);
        }
        else if (targetSeat is not null)
        {
            return new(false, "该商品无需指定目标。");
        }

        var price = item.GetUnitPrice(game, player) * quantity;
        if (!float.IsFinite(price) || price > player.Money)
            return new(false, "金币不足。");

        player.Money -= price;
        var message = item switch
        {
            StatItem stat => ApplyStat(stat, player, quantity),
            SingleItem single => ApplySingle(single, game, player),
            TargetedItem t => t.Apply(game, player, target!),
            _ => throw new InvalidOperationException($"未处理的商品类型：{item.GetType().Name}")
        };
        return new(true, message);
    }

    private static string ApplyStat(StatItem stat, Player player, float quantity)
    {
        stat.Add(player, quantity);
        return $"{player.Seat} 购买了{stat.Name}。";
    }

    private static string ApplySingle(SingleItem single, Game game, Player player)
    {
        single.Apply(game, player);
        return $"{player.Seat} 购买了{single.Name}。";
    }
}
