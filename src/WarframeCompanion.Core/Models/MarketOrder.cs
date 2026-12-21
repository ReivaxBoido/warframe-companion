namespace WarframeCompanion.Core.Models;

public enum OrderType
{
    Sell,
    Buy
}

public enum SellerStatus
{
    InGame,
    Online,
    Offline,
    Unknown
}

public sealed record MarketOrder(int Platinum, OrderType Type, SellerStatus SellerStatus, bool Visible);
