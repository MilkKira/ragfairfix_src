using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using RagfairFix.Services;

namespace RagfairFix.Patches;

/// <summary>
///     Clears the flea offer cache when a profile is deleted through
///     <see cref="SaveServer.RemoveProfile"/> (ProfileManager delete, launcher
///     delete). Without this the deleted profile's offers stay listed in the
///     in-memory flea cache until the server restarts.
/// </summary>
public sealed class RemoveProfileOfferCleanupPatch : AbstractPatch
{
    private static FleaOfferCacheSyncService _cacheSync = null!;
    private static SaveServer _saveServer = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public RemoveProfileOfferCleanupPatch(
        FleaOfferCacheSyncService cacheSync,
        SaveServer saveServer,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.remove-profile-offer-cleanup")
    {
        _cacheSync = cacheSync;
        _saveServer = saveServer;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(SaveServer), "RemoveProfile", [typeof(MongoId)]);
    }

    [PatchPrefix]
    private static void Prefix(MongoId sessionID, out List<MongoId> __state)
    {
        __state = [];
        try
        {
            if (_saveServer.ProfileExists(sessionID))
            {
                __state = _cacheSync.CaptureProfileOfferIds(_saveServer.GetProfile(sessionID));
            }
        }
        catch (Exception exception)
        {
            _logger.Error($"Failed to capture flea offers of profile {sessionID} before deletion.", exception);
        }
    }

    [PatchPostfix]
    private static void Postfix(MongoId sessionID, List<MongoId> __state)
    {
        try
        {
            _cacheSync.ClearProfileOffers(sessionID, __state);
        }
        catch (Exception exception)
        {
            _logger.Error($"Failed to clear cached flea offers of deleted profile {sessionID}.", exception);
        }
    }
}
