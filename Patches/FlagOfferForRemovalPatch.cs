using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Enums;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;
using RagfairFix.Services;

namespace RagfairFix.Patches;

/// <summary>
///     Independent Harmony patch for <see cref="RagfairController.FlagOfferForRemoval"/>.
///     The original method shortens a delisted offer's end time to
///     now + Sell.ExpireSeconds. This postfix registers the offer so
///     <see cref="ExpiredOfferThresholdBypassPatch"/> can make the very next
///     ragfair update return its items, instead of waiting for
///     <c>ExpiredOfferThreshold</c> expired offers to accumulate.
/// </summary>
public sealed class FlagOfferForRemovalPatch : AbstractPatch
{
    private static RagfairOfferService _ragfairOfferService = null!;
    private static ProfileHelper _profileHelper = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public FlagOfferForRemovalPatch(
        RagfairOfferService ragfairOfferService,
        ProfileHelper profileHelper,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.flag-offer-for-removal")
    {
        _ragfairOfferService = ragfairOfferService;
        _profileHelper = profileHelper;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(RagfairController),
            "FlagOfferForRemoval",
            [typeof(MongoId), typeof(MongoId)]);
    }

    [PatchPostfix]
    private static void Postfix(MongoId offerId, MongoId sessionId)
    {
        try
        {
            // The original method validates the offer belongs to the session
            // player, but the postfix runs even when the original bailed out
            // early. Re-check ownership using the player's own offer list.
            var pmcProfile = _profileHelper.GetPmcProfile(sessionId);
            var offerIsInSessionProfile = pmcProfile?.RagfairInfo?.Offers?.Any(offer => offer.Id == offerId) == true;
            if (!offerIsInSessionProfile)
            {
                return;
            }

            var offer = _ragfairOfferService.GetOfferByOfferId(offerId);
            if (offer is null || offer.CreatedBy != OfferCreator.Player)
            {
                // Offer is not cached on the flea or is not a player offer -
                // nothing to return early.
                return;
            }

            if (ImmediateReturnOfferRegistry.TryRegister(offerId))
            {
                _logger.Debug(
                    $"Registered delisted flea offer {offerId} (session {sessionId}) for immediate return after its end time.");
            }
        }
        catch (Exception exception)
        {
            _logger.Error($"Failed to register delisted flea offer {offerId} for immediate return.", exception);
        }
    }
}
