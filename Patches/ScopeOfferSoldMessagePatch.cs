using System.Reflection;
using HarmonyLib;
using RagfairFix.Services;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers;
using SPTarkov.Server.Core.Models.Common;

namespace RagfairFix.Patches;

/// <summary>
///     Marks only the native offer-sold locale formatting call as eligible for
///     the real-buyer nickname override.
/// </summary>
public sealed class ScopeOfferSoldMessagePatch : AbstractPatch
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="ScopeOfferSoldMessagePatch" /> class.
    /// </summary>
    public ScopeOfferSoldMessagePatch()
        : base("com.ch46284.ragfair-fix.scope-offer-sold-message")
    {
    }

    /// <inheritdoc />
    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(RagfairOfferHelper),
            "GetLocalisedOfferSoldMessage",
            [typeof(MongoId), typeof(int)]);
    }

    [PatchPrefix]
    private static void Prefix(out int __state)
    {
        __state = RealBuyerNicknameContext.EnterOfferSoldMessage();
    }

    [PatchFinalizer]
    private static Exception? Finalizer(int __state, Exception? __exception)
    {
        RealBuyerNicknameContext.RestoreOfferSoldMessageDepth(__state);
        return __exception;
    }
}
