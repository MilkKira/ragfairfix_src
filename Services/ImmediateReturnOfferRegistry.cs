using System.Collections.Concurrent;
using SPTarkov.Server.Core.Models.Common;

namespace RagfairFix.Services;

/// <summary>
///     In-memory registry of player flea offers that were manually delisted via
///     <c>RagfairController.FlagOfferForRemoval</c> and are waiting for their
///     shortened end time (now + Sell.ExpireSeconds) to pass so they can be
///     returned on the next ragfair update instead of waiting for the
///     <c>ExpiredOfferThreshold</c> batch gate.
/// </summary>
/// <remarks>
///     Entries are pruned once the offer leaves the ragfair offer holder (sold,
///     returned, or otherwise removed), so the registry never grows unbounded and
///     a repeated delist call cannot double-return an offer.
/// </remarks>
internal static class ImmediateReturnOfferRegistry
{
    private static readonly ConcurrentDictionary<MongoId, byte> PendingDelistedOffers = new();

    /// <summary>
    ///     Register a delisted offer for immediate return. Returns false when the
    ///     offer is already registered, which keeps repeated delist calls idempotent.
    /// </summary>
    public static bool TryRegister(MongoId offerId)
    {
        return PendingDelistedOffers.TryAdd(offerId, 0);
    }

    /// <summary>
    ///     Remove an offer from the registry once it no longer needs tracking.
    /// </summary>
    public static void TryUnregister(MongoId offerId)
    {
        PendingDelistedOffers.TryRemove(offerId, out _);
    }

    /// <summary>
    ///     Snapshot of all currently registered offer ids.
    /// </summary>
    public static IReadOnlyCollection<MongoId> GetRegistered()
    {
        return PendingDelistedOffers.Keys.ToArray();
    }
}
