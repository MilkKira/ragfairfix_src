using System.Collections.Concurrent;
using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using SPTarkov.Server.Core.Services;

namespace RagfairFix.Patches;

public sealed class ReturnUnsoldPlayerOfferOwnerPatch : AbstractPatch
{
    private static readonly ConcurrentDictionary<string, byte> LoggedOrphanOffers = new();
    private static SaveServer _saveServer = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public ReturnUnsoldPlayerOfferOwnerPatch(
        SaveServer saveServer,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.return-unsold-owner")
    {
        _saveServer = saveServer;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(RagfairOfferService),
            "ReturnUnsoldPlayerOffer",
            [typeof(RagfairOffer)]);
    }

    [PatchPrefix]
    private static bool Prefix(RagfairOffer playerOffer)
    {
        try
        {
            var user = playerOffer.User;
            if (user is null)
            {
                LogOrphanOnce(playerOffer, "offer has no user data");
                return false;
            }

            var pmcProfiles = _saveServer
                .GetProfiles()
                .Values
                .Select(profile => profile.CharacterData?.PmcData)
                .Where(pmc => pmc is not null)
                .Cast<PmcData>()
                .ToList();

            if (pmcProfiles.Any(pmc => pmc.Id == user.Id))
            {
                return true;
            }

            if (user.Aid.HasValue)
            {
                var aidMatches = pmcProfiles
                    .Where(pmc => pmc.Aid == user.Aid && pmc.Id.HasValue)
                    .Take(2)
                    .ToList();

                if (aidMatches.Count == 1)
                {
                    var oldPmcId = user.Id;
                    user.Id = aidMatches[0].Id!.Value;
                    _logger.Warning(
                        $"Recovered flea offer {playerOffer.Id} owner by AID {user.Aid}: " +
                        $"PMC id changed from {oldPmcId} to {user.Id}. The offer can now be returned by Ragman.");
                    return true;
                }

                if (aidMatches.Count > 1)
                {
                    LogOrphanOnce(playerOffer, $"AID {user.Aid} matched multiple profiles");
                    return false;
                }
            }

            LogOrphanOnce(
                playerOffer,
                $"no loaded profile matches PMC id {user.Id} or AID {user.Aid?.ToString() ?? "null"}");
            return false;
        }
        catch (Exception exception)
        {
            _logger.Error(
                $"Failed to validate flea offer {playerOffer.Id} owner. " +
                "The offer was skipped so other returns can continue.",
                exception);
            return false;
        }
    }

    private static void LogOrphanOnce(RagfairOffer playerOffer, string reason)
    {
        var offerId = playerOffer.Id.ToString();
        if (LoggedOrphanOffers.TryAdd(offerId, 0))
        {
            _logger.Error(
                $"Skipped orphaned flea offer {offerId} while returning unsold items: {reason}. " +
                "Other expired offers will continue processing; no orphaned items were deleted.");
        }
    }
}
