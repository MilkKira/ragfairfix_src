using System.Reflection;
using HarmonyLib;
using RagfairFix.Services;
using SPTarkov.Reflection.Patching;
using SPTarkov.Server.Core.Helpers;

namespace RagfairFix.Patches;

/// <summary>
///     Supplies the captured real player nickname when BotHelper is asked for
///     the buyer name inside the native offer-sold message formatter.
/// </summary>
public sealed class UseRealBuyerNicknamePatch : AbstractPatch
{
    /// <summary>
    ///     Initializes a new instance of the <see cref="UseRealBuyerNicknamePatch" /> class.
    /// </summary>
    public UseRealBuyerNicknamePatch()
        : base("com.ch46284.ragfair-fix.use-real-buyer-nickname")
    {
    }

    /// <inheritdoc />
    protected override MethodBase? GetTargetMethod()
    {
        return AccessTools.Method(
            typeof(BotHelper),
            "GetPmcNicknameOfMaxLength",
            [typeof(int), typeof(string)]);
    }

    [PatchPrefix]
    private static bool Prefix(int maxLength, ref string __result)
    {
        if (!RealBuyerNicknameContext.TryGetBuyerNickname(maxLength, out var buyerNickname))
        {
            return true;
        }

        __result = buyerNickname;
        return false;
    }
}
