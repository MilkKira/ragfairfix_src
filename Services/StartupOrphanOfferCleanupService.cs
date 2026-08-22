using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;

namespace RagfairFix.Services;

public sealed class StartupOrphanOfferCleanupService(
    SaveServer saveServer,
    ISptLogger<RagfairFixMod> logger)
{
    public async Task RepairOrphanedOfferOwnersAsync()
    {
        var repairedOffers = 0;
        var savedProfiles = 0;
        var skippedProfiles = 0;

        foreach (var (sessionId, profile) in saveServer.GetProfiles().ToArray())
        {
            try
            {
                var pmcData = profile.CharacterData?.PmcData;
                if (pmcData?.Id is not { } pmcId)
                {
                    skippedProfiles++;
                    logger.Warning(
                        $"Skipped startup flea cleanup for profile {sessionId}: PMC data or PMC id is missing.");
                    continue;
                }

                var offers = pmcData.RagfairInfo?.Offers;
                if (offers is not { Count: > 0 })
                {
                    continue;
                }

                var profileRepairCount = 0;
                foreach (var offer in offers)
                {
                    if (RepairOfferOwner(offer, pmcData, pmcId))
                    {
                        profileRepairCount++;
                    }
                }

                if (profileRepairCount == 0)
                {
                    continue;
                }

                await saveServer.SaveProfileAsync(sessionId);
                repairedOffers += profileRepairCount;
                savedProfiles++;
                logger.Warning(
                    $"Repaired {profileRepairCount} orphaned flea offer owner(s) in profile {sessionId}.");
            }
            catch (Exception exception)
            {
                skippedProfiles++;
                logger.Error(
                    $"Startup flea cleanup failed for profile {sessionId}; other profiles will continue.",
                    exception);
            }
        }

        logger.Info(
            $"Startup flea cleanup completed: repairedOffers={repairedOffers}, " +
            $"savedProfiles={savedProfiles}, skippedProfiles={skippedProfiles}.");
    }

    private static bool RepairOfferOwner(RagfairOffer offer, PmcData pmcData, MongoId pmcId)
    {
        var expectedAid = pmcData.Aid;
        var user = offer.User;

        if (user is null)
        {
            offer.User = new RagfairOfferUser
            {
                Id = pmcId,
                Aid = expectedAid,
                Nickname = pmcData.Info?.Nickname,
                Rating = pmcData.RagfairInfo?.Rating,
                IsRatingGrowing = pmcData.RagfairInfo?.IsRatingGrowing,
                MemberType = pmcData.Info?.MemberCategory,
                SelectedMemberCategory = pmcData.Info?.SelectedMemberCategory
            };
            return true;
        }

        if (user.Id == pmcId && user.Aid == expectedAid)
        {
            return false;
        }

        user.Id = pmcId;
        user.Aid = expectedAid;
        return true;
    }
}
