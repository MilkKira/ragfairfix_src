using System.Reflection;
using HarmonyLib;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Models.Eft.Profile;
using SPTarkov.Server.Core.Models.Utils;
using SPTarkov.Server.Core.Servers;
using RagfairFix.Services;

namespace RagfairFix.Patches;

/// <summary>
///     Registers the offers of an added profile in the flea cache immediately
///     (<see cref="SaveServer.AddProfile"/>), so a ProfileManager upload shows on
///     the flea right away instead of only after a server restart. Profile
///     creation also goes through AddProfile, but a fresh profile has no offers.
/// </summary>
public sealed class AddProfileOfferRegisterPatch : AbstractPatch
{
    private static FleaOfferCacheSyncService _cacheSync = null!;
    private static ISptLogger<RagfairFixMod> _logger = null!;

    public AddProfileOfferRegisterPatch(
        FleaOfferCacheSyncService cacheSync,
        ISptLogger<RagfairFixMod> logger)
        : base("com.ch46284.ragfair-fix.add-profile-offer-register")
    {
        _cacheSync = cacheSync;
        _logger = logger;
    }

    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(typeof(SaveServer), "AddProfile", [typeof(SptProfile)]);
    }

    [PatchPostfix]
    private static void Postfix(SptProfile profileDetails)
    {
        try
        {
            _cacheSync.RegisterProfileOffers(profileDetails);
        }
        catch (Exception exception)
        {
            _logger.Error("Failed to register flea offers of the added profile.", exception);
        }
    }
}
