using System.Reflection;
using HarmonyLib;
using RagfairFix.Services;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Controllers;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Models.Eft.ItemEvent;
using SPTarkov.Server.Core.Models.Eft.Ragfair;
using SPTarkov.Server.Core.Models.Eft.Trade;

namespace RagfairFix.Patches;

/// <summary>
///     Captures the actual buyer profile nickname while SPT processes a
///     player-owned flea offer. Simulated ragfair purchases do not call this
///     TradeController method and therefore keep their native random nickname.
/// </summary>
public sealed class CaptureRealBuyerNicknamePatch : AbstractPatch
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="CaptureRealBuyerNicknamePatch" /> class.
    /// </summary>
    public CaptureRealBuyerNicknamePatch()
        : base("com.ch46284.ragfair-fix.capture-real-buyer-nickname")
    {
    }

    /// <inheritdoc />
    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(TradeController),
            "BuyPmcItemFromRagfair",
            [
                typeof(MongoId),
                typeof(PmcData),
                typeof(RagfairOffer),
                typeof(OfferRequest),
                typeof(ItemEventRouterResponse)
            ]);
    }

    [PatchPrefix]
    private static void Prefix(PmcData pmcData, out string? __state)
    {
        __state = RealBuyerNicknameContext.PushBuyerNickname(pmcData.Info?.Nickname);
    }

    [PatchFinalizer]
    private static Exception? Finalizer(string? __state, Exception? __exception)
    {
        RealBuyerNicknameContext.RestoreBuyerNickname(__state);
        return __exception;
    }
}
