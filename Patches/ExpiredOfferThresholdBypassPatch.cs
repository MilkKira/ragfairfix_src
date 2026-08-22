using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Utils;
using RagfairFix.Services;

namespace RagfairFix.Patches;

/// <summary>
///     Bypasses the <c>ExpiredOfferThreshold</c> batch gate whenever a
///     manually-delisted player offer has reached its shortened end time
///     (now + Sell.ExpireSeconds). The very next ragfair update then runs the
///     native expired-offer pass, which returns the items via Ragman mail and
///     removes the offer through <c>RagfairOfferService.ReturnUnsoldPlayerOffer</c>.
/// </summary>
public sealed class ExpiredOfferThresholdBypassPatch : AbstractPatch
{
    private static TimeUtil _timeUtil = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public ExpiredOfferThresholdBypassPatch(
        TimeUtil timeUtil,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.expired-offer-threshold-bypass")
    {
        _timeUtil = timeUtil;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(RagfairOfferService),
            "EnoughExpiredOffersExistToProcess",
            Type.EmptyTypes);
    }

    [PatchPrefix]
    private static bool Prefix(RagfairOfferService __instance, ref bool __result)
    {
        try
        {
            var now = _timeUtil.GetTimeStamp();

            foreach (var offerId in ImmediateReturnOfferRegistry.GetRegistered())
            {
                var offer = __instance.GetOfferByOfferId(offerId);
                if (offer is null)
                {
                    // The offer is no longer on the flea - it sold before
                    // expiry or was already returned/removed. Nothing left to
                    // wait on, drop the registration.
                    ImmediateReturnOfferRegistry.TryUnregister(offerId);
                    continue;
                }

                if (offer.EndTime <= now)
                {
                    // The delisted offer has waited out Sell.ExpireSeconds;
                    // force the expired-offer pass to run on this update.
                    __result = true;
                    return false;
                }
            }

            // No delisted offer is ready yet; keep the native threshold.
            return true;
        }
        catch (Exception exception)
        {
            _logger.Error(
                "Failed to evaluate delisted offers for immediate return; " +
                "falling back to the native expired-offer threshold.",
                exception);
            return true;
        }
    }
}
