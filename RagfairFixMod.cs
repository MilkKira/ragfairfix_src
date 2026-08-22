using RagfairFix.Patches;
using RagfairFix.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services;
using SPTarkov.Server.Core.Utils;

namespace RagfairFix;

[Injectable(TypePriority = OnLoadOrder.SaveCallbacks + 1)]
public class RagfairFixMod(
    ISptLogger<RagfairFixMod> logger,
    SaveServer saveServer,
    RagfairOfferService ragfairOfferService,
    ProfileHelper profileHelper,
    TimeUtil timeUtil) : IOnLoad
{
    public async Task OnLoad()
    {
        new ReturnUnsoldPlayerOfferQuantityPatch().Enable();
        new ReturnUnsoldPlayerOfferOwnerPatch(saveServer, logger).Enable();

        EnableImmediateDelistedOfferReturn();
        EnableOfferCacheSync();
        EnableRealBuyerNickname();

        var cleanupService = new StartupOrphanOfferCleanupService(saveServer, logger);
        await cleanupService.RepairOrphanedOfferOwnersAsync();

        logger.Info("Ragfair fix loaded");
    }

    /// <summary>
    ///     Enables the "delist, wait Sell.ExpireSeconds, then return the items on
    ///     the next ragfair update" feature. Isolated so a target discovery or
    ///     Harmony failure here cannot abort the existing unsold-offer fixes.
    /// </summary>
    private void EnableImmediateDelistedOfferReturn()
    {
        try
        {
            new FlagOfferForRemovalPatch(ragfairOfferService, profileHelper, logger).Enable();
            new ExpiredOfferThresholdBypassPatch(timeUtil, logger).Enable();
            logger.Info("Immediate return of manually delisted offers enabled");
        }
        catch (Exception exception)
        {
            logger.Error(
                "Failed to enable immediate return of manually delisted offers; " +
                "existing unsold-offer fixes remain active and the native " +
                "ExpiredOfferThreshold behavior is kept.",
                exception);
        }
    }

    /// <summary>
    ///     Enables the "profile delete clears cached flea offers, profile upload
    ///     registers them immediately" feature. Isolated so a failure here cannot
    ///     abort the other fixes; without it the cache only refreshes on restart.
    /// </summary>
    private void EnableOfferCacheSync()
    {
        try
        {
            var cacheSync = new FleaOfferCacheSyncService(ragfairOfferService, logger);
            new RemoveProfileOfferCleanupPatch(cacheSync, saveServer, logger).Enable();
            new DeleteProfileByIdOfferCleanupPatch(cacheSync, saveServer, logger).Enable();
            new AddProfileOfferRegisterPatch(cacheSync, logger).Enable();
            logger.Info("Flea offer cache sync on profile delete/upload enabled");
        }
        catch (Exception exception)
        {
            logger.Error(
                "Failed to enable flea offer cache sync for profile delete/upload; " +
                "offers will only refresh after a server restart.",
                exception);
        }
    }

    /// <summary>
    ///     Replaces the random buyer name in Ragman's offer-sold mail only when
    ///     another loaded player profile actually purchased the offer. The
    ///     native random name remains in use for simulated ragfair sales.
    /// </summary>
    private void EnableRealBuyerNickname()
    {
        try
        {
            new CaptureRealBuyerNicknamePatch().Enable();
            new ScopeOfferSoldMessagePatch().Enable();
            new UseRealBuyerNicknamePatch().Enable();
            logger.Info("Real player nicknames in Ragman offer-sold messages enabled");
        }
        catch (Exception exception)
        {
            logger.Error(
                "Failed to enable real player nicknames in Ragman offer-sold messages; " +
                "SPT will keep using random PMC nicknames.",
                exception);
        }
    }
}
