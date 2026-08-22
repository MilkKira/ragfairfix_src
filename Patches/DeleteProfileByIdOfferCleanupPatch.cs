using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using RagfairFix.Services;

namespace RagfairFix.Patches;

/// <summary>
///     Clears the flea offer cache when a profile is removed from memory through
///     <see cref="SaveServer.DeleteProfileById"/>. This is the path used by a
///     ProfileManager upload (old profile is removed before the new one is added),
///     so the stale offers of the previous profile disappear before the uploaded
///     profile's offers are registered.
/// </summary>
public sealed class DeleteProfileByIdOfferCleanupPatch : AbstractPatch
{
    private static FleaOfferCacheSyncService _cacheSync = null!;
    private static SaveServer _saveServer = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public DeleteProfileByIdOfferCleanupPatch(
        FleaOfferCacheSyncService cacheSync,
        SaveServer saveServer,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.delete-profile-by-id-offer-cleanup")
    {
        _cacheSync = cacheSync;
        _saveServer = saveServer;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(SaveServer), "DeleteProfileById", [typeof(MongoId)]);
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
            _logger.Error($"Failed to capture flea offers of profile {sessionID} before removal.", exception);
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
            _logger.Error($"Failed to clear cached flea offers of removed profile {sessionID}.", exception);
        }
    }
}
