using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;

namespace RagfairFix.Services;

/// <summary>
///     Keeps the in-memory flea offer cache (<c>RagfairOfferHolder</c>) in sync
///     when a profile is removed from or added to the <c>SaveServer</c>, so
///     ProfileManager delete/upload operations take effect immediately instead of
///     waiting for a server restart.
/// </summary>
public sealed class FleaOfferCacheSyncService(
    RagfairOfferService ragfairOfferService,
    ISptLogger<RagfairFixMod> logger)
{
    /// <summary>
    ///     Collect the offer ids stored on a profile before it is removed.
    ///     Returns an empty list when the profile has no offer data.
    /// </summary>
    public List<MongoId> CaptureProfileOfferIds(SptProfile profile)
    {
        var offers = profile?.CharacterData?.PmcData?.RagfairInfo?.Offers;
        return offers is { Count: > 0 } ? offers.Select(offer => offer.Id).ToList() : [];
    }

    /// <summary>
    ///     Remove the captured offers of a profile from the flea cache and from
    ///     the immediate-return registry. Offers that are no longer cached are
    ///     skipped silently.
    /// </summary>
    public void ClearProfileOffers(MongoId sessionId, IReadOnlyCollection<MongoId> offerIds)
    {
        if (offerIds is not { Count: > 0 })
        {
            return;
        }

        var removed = 0;
        foreach (var offerId in offerIds)
        {
            if (!ragfairOfferService.DoesOfferExist(offerId))
            {
                continue;
            }

            ragfairOfferService.RemoveOfferById(offerId);
            ImmediateReturnOfferRegistry.TryUnregister(offerId);
            removed++;
        }

        if (removed > 0)
        {
            logger.Info($"Removed {removed} cached flea offer(s) of profile {sessionId}");
        }
    }

    /// <summary>
    ///     Register the offers of an added profile in the flea cache immediately,
    ///     mirroring what <c>RagfairOfferService.AddPlayerOffers</c> does at
    ///     startup. Offers that are already cached are left untouched so no
    ///     duplicate offers are created.
    /// </summary>
    public void RegisterProfileOffers(SptProfile profile)
    {
        var pmcData = profile?.CharacterData?.PmcData;
        var offers = pmcData?.RagfairInfo?.Offers;
        if (offers is not { Count: > 0 })
        {
            return;
        }

        var added = 0;
        foreach (var offer in offers)
        {
            offer.CreatedBy = OfferCreator.Player;
            if (ragfairOfferService.DoesOfferExist(offer.Id))
            {
                continue;
            }

            ragfairOfferService.AddOffer(offer);
            added++;
        }

        if (added > 0)
        {
            var profileId = pmcData?.Id?.ToString() ?? "unknown";
            logger.Info($"Registered {added} flea offer(s) for profile {profileId}");
        }
    }
}

